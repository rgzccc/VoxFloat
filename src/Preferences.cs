using System.Text.Json;

namespace VoxFloat;

internal sealed class Preferences
{
    public bool SystemAudio { get; set; }
    public string InputId { get; set; } = "";
    public string OutputId { get; set; } = "";
    public bool Animated { get; set; } = true;
    public int Size { get; set; } = 40;
    public int Ink { get; set; }
    public double Hold { get; set; } = 2.2;
    public bool Saver { get; set; }
    public int Typeface { get; set; }
    public bool TrayOnClose { get; set; } = true;
    public bool Backplate { get; set; }
    public string Monitor { get; set; } = "";
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.78;
    [System.Text.Json.Serialization.JsonIgnore]
    public string ActiveDevice
    {
        get => SystemAudio ? OutputId : InputId;
        set { if (SystemAudio) OutputId = value; else InputId = value; }
    }

    private static string FileName => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoxFloat", "settings.json");

    public static Preferences Load()
    {
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new();
            p.Size = Math.Clamp(p.Size, 24, 64);
            p.Hold = Math.Clamp(p.Hold, .8, 5);
            p.Ink = Math.Clamp(p.Ink, 0, 4);
            p.Typeface = Math.Clamp(p.Typeface, 0, 2);
            p.InputId ??= "";
            p.OutputId ??= "";
            return p;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
            File.Move(FileName + ".tmp", FileName, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
