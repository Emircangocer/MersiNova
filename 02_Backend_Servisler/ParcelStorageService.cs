using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MersiNova
{
    public static class ParcelStorageService
    {
        private static string GetUserFilePath(string username)
        {
            string safeUser = string.IsNullOrWhiteSpace(username) ? "default" : username.Trim().ToLowerInvariant();
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UserData");
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            return Path.Combine(dir, $"parcels_{safeUser}.json");
        }

        public static List<FarmerParcelInfo> LoadUserParcels(string username)
        {
            string path = GetUserFilePath(username);
            if (!File.Exists(path))
                return new List<FarmerParcelInfo>();

            try
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<List<FarmerParcelInfo>>(json) ?? new List<FarmerParcelInfo>();
            }
            catch
            {
                return new List<FarmerParcelInfo>();
            }
        }

        public static void SaveUserParcels(string username, List<FarmerParcelInfo> parcels)
        {
            string path = GetUserFilePath(username);
            var options = new JsonSerializerOptions { WriteIndented = true };
            string json = JsonSerializer.Serialize(parcels, options);
            File.WriteAllText(path, json);
        }

        public static bool HasSavedParcels(string username)
        {
            return LoadUserParcels(username).Count > 0;
        }
    }
}