using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace MersiNova
{
    public class YoloDetection
    {
        public string ModelType { get; set; } = ""; // "olgunluk", "hastalik" veya "birlesik"
        public int ClassId { get; set; }
        public string Label { get; set; } = "";
        public float Confidence { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
    }

    public class YoloPredictionSummary
    {
        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }
        public List<YoloDetection> RipenessDetections { get; set; } = new();
        public List<YoloDetection> DiseaseDetections { get; set; } = new();
        public bool HasRipenessModel { get; set; }
        public bool HasDiseaseModel { get; set; }
    }

    /// <summary>
    /// Ultralytics YOLOv8 / YOLO11 ONNX modellerini (640x640) dogrudan C# WPF icinde
    /// harici goruntu kutuphanesi olmadan calistirir.
    /// </summary>
    public sealed class YoloOnnxDetector : IDisposable
    {
        private readonly InferenceSession _session;
        private readonly string _inputName;
        private readonly int _inputWidth;
        private readonly int _inputHeight;
        private readonly Dictionary<int, string> _classNames;
        private readonly string _modelType;

        public IReadOnlyDictionary<int, string> ClassNames => _classNames;

        public YoloOnnxDetector(string onnxModelPath, string modelType = "genel")
        {
            if (!File.Exists(onnxModelPath))
                throw new FileNotFoundException($"YOLO ONNX modeli bulunamadi: {onnxModelPath}");

            _modelType = modelType;
            var options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
            };

            _session = new InferenceSession(onnxModelPath, options);
            var inputMeta = _session.InputMetadata.First();
            _inputName = inputMeta.Key;

            var dims = inputMeta.Value.Dimensions;
            _inputHeight = dims.Length >= 4 && dims[2] > 0 ? dims[2] : 640;
            _inputWidth = dims.Length >= 4 && dims[3] > 0 ? dims[3] : 640;

            _classNames = ParseUltralyticsNames(_session.ModelMetadata.CustomMetadataMap);
        }

        public (List<YoloDetection> detections, int imgW, int imgH) Detect(
            string imagePath,
            float confThreshold = 0.45f,
            float iouThreshold = 0.45f)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(imagePath), UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            int origW = bitmap.PixelWidth;
            int origH = bitmap.PixelHeight;

            // Letterbox: en-boy oranini koruyarak 640x640 gri tuvale yerlestir
            float scale = Math.Min((float)_inputWidth / origW, (float)_inputHeight / origH);
            double newW = Math.Round(origW * scale);
            double newH = Math.Round(origH * scale);
            double padX = (_inputWidth - newW) / 2.0;
            double padY = (_inputHeight - newH) / 2.0;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(
                    new SolidColorBrush(Color.FromRgb(114, 114, 114)),
                    null,
                    new Rect(0, 0, _inputWidth, _inputHeight));
                dc.DrawImage(bitmap, new Rect(padX, padY, newW, newH));
            }

            var rtb = new RenderTargetBitmap(_inputWidth, _inputHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);

            var bgra = new FormatConvertedBitmap(rtb, PixelFormats.Bgra32, null, 0);
            int stride = _inputWidth * 4;
            byte[] pixels = new byte[_inputHeight * stride];
            bgra.CopyPixels(pixels, stride, 0);

            var tensor = new DenseTensor<float>(new[] { 1, 3, _inputHeight, _inputWidth });
            for (int y = 0; y < _inputHeight; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < _inputWidth; x++)
                {
                    int idx = rowOffset + x * 4;
                    tensor[0, 0, y, x] = pixels[idx + 2] / 255f; // R
                    tensor[0, 1, y, x] = pixels[idx + 1] / 255f; // G
                    tensor[0, 2, y, x] = pixels[idx + 0] / 255f; // B
                }
            }

            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor(_inputName, tensor)
            };

            using var results = _session.Run(inputs);
            var output = results.First().AsTensor<float>();
            // Ultralytics cikti sekli: [1, 4 + num_classes, num_anchors]
            int channels = output.Dimensions[1];
            int anchors = output.Dimensions[2];
            int numClasses = channels - 4;

            var candidates = new List<YoloDetection>();
            for (int i = 0; i < anchors; i++)
            {
                float bestScore = 0f;
                int bestClass = -1;
                for (int c = 0; c < numClasses; c++)
                {
                    float score = output[0, 4 + c, i];
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestClass = c;
                    }
                }

                if (bestScore < confThreshold || bestClass < 0)
                    continue;

                float cx = output[0, 0, i];
                float cy = output[0, 1, i];
                float bw = output[0, 2, i];
                float bh = output[0, 3, i];

                float x1 = Math.Clamp((cx - bw / 2f - (float)padX) / scale, 0, origW);
                float y1 = Math.Clamp((cy - bh / 2f - (float)padY) / scale, 0, origH);
                float x2 = Math.Clamp((cx + bw / 2f - (float)padX) / scale, 0, origW);
                float y2 = Math.Clamp((cy + bh / 2f - (float)padY) / scale, 0, origH);

                candidates.Add(new YoloDetection
                {
                    ModelType = _modelType,
                    ClassId = bestClass,
                    Label = _classNames.TryGetValue(bestClass, out var lbl) ? lbl : $"class_{bestClass}",
                    Confidence = bestScore,
                    X = x1,
                    Y = y1,
                    Width = Math.Max(1, x2 - x1),
                    Height = Math.Max(1, y2 - y1)
                });
            }

            return (ApplyNms(candidates, iouThreshold), origW, origH);
        }

        private static List<YoloDetection> ApplyNms(List<YoloDetection> boxes, float iouThreshold)
        {
            var result = new List<YoloDetection>();
            foreach (var group in boxes.GroupBy(b => b.ClassId))
            {
                var sorted = group.OrderByDescending(b => b.Confidence).ToList();
                while (sorted.Count > 0)
                {
                    var current = sorted[0];
                    result.Add(current);
                    sorted.RemoveAt(0);
                    sorted.RemoveAll(other => ComputeIoU(current, other) > iouThreshold);
                }
            }
            return result.OrderByDescending(b => b.Confidence).ToList();
        }

        private static float ComputeIoU(YoloDetection a, YoloDetection b)
        {
            float interX1 = Math.Max(a.X, b.X);
            float interY1 = Math.Max(a.Y, b.Y);
            float interX2 = Math.Min(a.X + a.Width, b.X + b.Width);
            float interY2 = Math.Min(a.Y + a.Height, b.Y + b.Height);

            float interW = Math.Max(0, interX2 - interX1);
            float interH = Math.Max(0, interY2 - interY1);
            float interArea = interW * interH;
            float unionArea = a.Width * a.Height + b.Width * b.Height - interArea;
            return unionArea <= 0 ? 0 : interArea / unionArea;
        }

        private static Dictionary<int, string> ParseUltralyticsNames(IReadOnlyDictionary<string, string> metadata)
        {
            var dict = new Dictionary<int, string>();
            if (!metadata.TryGetValue("names", out var raw) || string.IsNullOrWhiteSpace(raw))
                return dict;

            var matches = Regex.Matches(raw, @"(\d+)\s*:\s*['""]([^'""]+)['""]");
            foreach (Match m in matches)
            {
                if (int.TryParse(m.Groups[1].Value, out int id))
                    dict[id] = m.Groups[2].Value;
            }
            return dict;
        }

        public void Dispose()
        {
            _session.Dispose();
        }
    }

    /// <summary>
    /// 03_YapayZeka_YOLO/models altindaki limon_olgunluk.onnx ve limon_hastalik.onnx
    /// (veya limon_birlesik.onnx) modellerini otomatik yukler ve birlikte calistirir.
    /// </summary>
    public sealed class MersiNovaYoloEngine : IDisposable
    {
        private readonly YoloOnnxDetector? _ripenessDetector;
        private readonly YoloOnnxDetector? _diseaseDetector;

        public bool IsReady => _ripenessDetector != null || _diseaseDetector != null;
        public bool HasRipenessModel => _ripenessDetector != null;
        public bool HasDiseaseModel => _diseaseDetector != null;

        public MersiNovaYoloEngine(string? modelsDirectory = null)
        {
            string dir = modelsDirectory ?? ResolveModelsDirectory();
            string ripenessPath = Path.Combine(dir, "limon_olgunluk.onnx");
            string diseasePath = Path.Combine(dir, "limon_hastalik.onnx");
            string unifiedPath = Path.Combine(dir, "limon_birlesik.onnx");

            if (File.Exists(ripenessPath))
                _ripenessDetector = new YoloOnnxDetector(ripenessPath, "olgunluk");

            if (File.Exists(diseasePath))
                _diseaseDetector = new YoloOnnxDetector(diseasePath, "hastalik");

            if (!IsReady && File.Exists(unifiedPath))
                _ripenessDetector = new YoloOnnxDetector(unifiedPath, "birlesik");
        }

        public YoloPredictionSummary Analyze(string imagePath, float confThreshold = 0.45f)
        {
            var summary = new YoloPredictionSummary
            {
                HasRipenessModel = HasRipenessModel,
                HasDiseaseModel = HasDiseaseModel
            };

            if (_ripenessDetector != null)
            {
                var (dets, w, h) = _ripenessDetector.Detect(imagePath, confThreshold);
                summary.RipenessDetections = dets;
                summary.ImageWidth = w;
                summary.ImageHeight = h;
            }

            if (_diseaseDetector != null)
            {
                var (dets, w, h) = _diseaseDetector.Detect(imagePath, confThreshold);
                summary.DiseaseDetections = dets;
                if (summary.ImageWidth == 0)
                {
                    summary.ImageWidth = w;
                    summary.ImageHeight = h;
                }
            }

            return summary;
        }

        private static string ResolveModelsDirectory()
        {
            string[] candidates =
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "03_YapayZeka_YOLO", "models"),
                Path.Combine(Directory.GetCurrentDirectory(), "03_YapayZeka_YOLO", "models"),
            };

            foreach (var c in candidates)
            {
                if (Directory.Exists(c))
                    return c;
            }
            return candidates[0];
        }

        public void Dispose()
        {
            _ripenessDetector?.Dispose();
            _diseaseDetector?.Dispose();
        }
    }
}
