using System.IO;
using System.Text.Json;
using AltSpace.Models;

namespace AltSpace.Services;

public static class TileStore
{
    static TileStore()
    {
        try
        {
            var newDir = DataDir;
            var oldDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "W10TileLauncher");

            if (string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(oldDir))
            {
                return;
            }

            Directory.CreateDirectory(newDir);
            foreach (var name in new[] { "tiles.json", "settings.json" })
            {
                var source = Path.Combine(oldDir, name);
                var target = Path.Combine(newDir, name);
                if (File.Exists(source) && !File.Exists(target))
                {
                    File.Copy(source, target);
                }
            }
        }
        catch
        {
        }
    }

    public static string DataDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AltSpace");

    public static string TilesPath => Path.Combine(DataDir, "tiles.json");

    public static List<TileData> Load()
    {
        try
        {
            if (File.Exists(TilesPath))
            {
                var json = File.ReadAllText(TilesPath);
                return JsonSerializer.Deserialize<List<TileData>>(json) ?? new List<TileData>();
            }
        }
        catch
        {
        }

        return new List<TileData>();
    }

    public static void Save(IEnumerable<TileData> tiles)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var json = JsonSerializer.Serialize(tiles, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(TilesPath, json);
        }
        catch
        {
        }
    }
}
