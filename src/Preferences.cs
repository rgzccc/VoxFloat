using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoxFloat.Captions;
using VoxFloat.Vocabulary;

namespace VoxFloat;

internal sealed class Preferences
{
    public bool SystemAudio { get; set; }
    public string InputId { get; set; } = "";
    public string OutputId { get; set; } = "";
    public string StyleId { get; set; } = "floating";
    public Dictionary<string, CaptionPaint> Materials { get; set; } = [];

    internal void SelectStyle(string id)
    {
        if (!CaptionStyle.IsKnown(id) || StyleId == id) return;
        static string Group(string style) => style == "classic" ? "floating" : style;
        Materials[Group(StyleId)] = CaptionPaint.From(this);
        StyleId = id;
        (Materials.GetValueOrDefault(Group(id)) ?? CaptionPaint.Default(id)).Apply(this);
    }
    [JsonIgnore]
    public bool Animated
    {
        get => StyleId == "floating";
        set => StyleId = value ? "floating" : "classic";
    }
    public int Size { get; set; } = 42;
    public double Hold { get; set; } = 1.4;
    public bool Saver { get; set; }
    public int Typeface { get; set; }
    public bool TrayOnClose { get; set; } = true;
    public bool Backplate { get; set; }
    public string Monitor { get; set; } = "";
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.78;

    public int MaxChars { get; set; } = 18;
    public double PauseSeconds { get; set; } = .65;
    public double MaxSeconds { get; set; } = Audio.SpeechOptions.DefaultSeconds;
    public bool Intonation { get; set; } = true;
    public bool Accurate { get; set; } = true;

    public string Corrections { get; set; } = "";
    public List<WordPack> Packs { get; set; } = WordPack.Defaults();
    public string ModelId { get; set; } = Audio.ModelCatalog.DefaultId;
    public string CloudModelId { get; set; } = "";
    public bool CloudTerms { get; set; }
    public bool CloudFallback { get; set; } = true;

    [JsonIgnore]
    public Audio.Cloud.ICloudProvider? Cloud => Audio.Cloud.CloudCatalog.Find(CloudModelId);
    public bool KeywordDetection { get; set; }
    [JsonIgnore] public Dictionary<string, string[]> Voices { get; set; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VoiceData
    {
        get => LocalVoices.Protect(Voices);
        set => Voices = LocalVoices.Unprotect(value);
    }
    public bool WordEffects { get; set; } = true;
    public bool GameMode { get; set; }
    public bool DisableKeys { get; set; }
    public string Nickname { get; set; } = "";
    public bool SimplePeers { get; set; }
    public bool RoomRows { get; set; }

    // Save only the OBS endpoint, never the permission to broadcast after a restart.
    public int ObsPort { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ObsSecret { get; set; }

    internal string ObsKey()
    {
        if (ObsSecret is { Length: > 0 and < 4096 })
        {
            try
            {
                byte[] key = ProtectedData.Unprotect(Convert.FromBase64String(ObsSecret), null, DataProtectionScope.CurrentUser);
                if (key.Length == 16) return Convert.ToHexStringLower(key);
            }
            catch (Exception error) when (error is FormatException or CryptographicException) { }
        }
        byte[] fresh = RandomNumberGenerator.GetBytes(16);
        ObsSecret = Convert.ToBase64String(ProtectedData.Protect(fresh, null, DataProtectionScope.CurrentUser));
        return Convert.ToHexStringLower(fresh);
    }

    public string FillMode { get; set; } = "vertical";
    public string PrimaryColor { get; set; } = "#ED499E";
    public string SecondaryColor { get; set; } = "#36E4DC";
    public string OutlineColor { get; set; } = "#FFFFFF";
    public double Blend { get; set; } = .85;
    public double OutlineWidth { get; set; } = 1.2;
    public bool LightFace { get; set; } = true;

    public double Spread { get; set; } = 1;
    public double BurstSpeed { get; set; } = 1;
    public double Gravity { get; set; } = 1;
    public bool FollowMouse { get; set; }
    public bool VoiceSize { get; set; }
    public double VoiceGrowth { get; set; } = .30;

    [JsonIgnore]
    public string ActiveDevice
    {
        get => SystemAudio ? OutputId : InputId;
        set { if (SystemAudio) OutputId = value; else InputId = value; }
    }

    private static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoxFloat");
    private static string FileName => Path.Combine(Folder, "settings-v3.json");

    public static Preferences Load()
    {
        try
        {
            var file = new[] { FileName, Path.Combine(Folder, "settings-v2.json"), Path.Combine(Folder, "settings.json") }
                .FirstOrDefault(File.Exists);
            if (file == null) return new();
            return Parse(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    internal static bool ValidHex(string? s) => s is { Length: 7 } && s[0] == '#' &&
        s.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") == -1;

    internal static Preferences Parse(string json)
    {
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(json) ?? new();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return new();
            var defaults = new Preferences();
            if (!doc.RootElement.TryGetProperty(nameof(FillMode), out _) &&
                doc.RootElement.TryGetProperty("Ink", out var legacy) && legacy.ValueKind == JsonValueKind.Number &&
                legacy.TryGetInt32(out int index))
            {
                string[] palette = ["#FFFFFF", "#FFE4A3", "#FFBFD9", "#A3F1FF", "#D8C4FF"];
                p.PrimaryColor = palette[Math.Clamp(index, 0, palette.Length - 1)];
                p.FillMode = "solid";
                p.OutlineColor = "#222139";
                p.OutlineWidth = 2;
                p.LightFace = false;
            }
            if (!doc.RootElement.TryGetProperty(nameof(StyleId), out _) &&
                doc.RootElement.TryGetProperty(nameof(Animated), out var animation) &&
                animation.ValueKind is JsonValueKind.True or JsonValueKind.False)
                p.Animated = animation.GetBoolean();
            if (!CaptionStyle.IsKnown(p.StyleId)) p.StyleId = defaults.StyleId;
            p.Materials = (p.Materials ?? []).Where(kv => CaptionStyle.IsKnown(kv.Key) && kv.Value is { Valid: true })
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            if (p.FillMode is not ("solid" or "vertical" or "horizontal")) p.FillMode = defaults.FillMode;
            if (!ValidHex(p.PrimaryColor)) p.PrimaryColor = defaults.PrimaryColor;
            if (!ValidHex(p.SecondaryColor)) p.SecondaryColor = defaults.SecondaryColor;
            if (!ValidHex(p.OutlineColor)) p.OutlineColor = defaults.OutlineColor;
            p.Size = Math.Clamp(p.Size, 24, 64);
            p.Hold = Math.Clamp(p.Hold, .2, 5);
            p.MaxChars = Math.Clamp(p.MaxChars, 8, 42);
            p.PauseSeconds = Math.Clamp(p.PauseSeconds, .35, 1.5);
            p.MaxSeconds = Audio.SpeechOptions.ClampSeconds(p.MaxSeconds);
            p.Blend = Math.Clamp(p.Blend, 0, 1);
            p.OutlineWidth = Math.Clamp(p.OutlineWidth, 0, 5);
            p.Spread = Math.Clamp(p.Spread, .3, 2);
            p.BurstSpeed = Math.Clamp(p.BurstSpeed, .3, 2);
            p.Gravity = Math.Clamp(p.Gravity, .3, 2);
            p.VoiceGrowth = Math.Clamp(p.VoiceGrowth, .05, .50);
            if (p.ObsPort is < 1024 or > 65535) p.ObsPort = 0;
            p.Typeface = Math.Clamp(p.Typeface, 0, 2);
            p.X = Math.Clamp(p.X, 0, 1);
            p.Y = Math.Clamp(p.Y, 0, 1);
            p.InputId ??= "";
            p.OutputId ??= "";
            p.Monitor ??= "";
            if (p.Corrections == null || !WordCorrections.TryParse(p.Corrections, out _, out _)) p.Corrections = "";
            if (!WordPack.Plain(p.Nickname, 16)) p.Nickname = "";
            if (p.Packs == null || !doc.RootElement.TryGetProperty(nameof(Packs), out _))
                p.Packs = WordPack.Defaults(p.Corrections);
            try { WordPack.ValidateLibrary(p.Packs); }
            catch (InvalidDataException) { p.Packs = WordPack.Defaults(); }
            // Upgrade the shipped greeting only once, leaving custom pronunciations and opt-in state intact.
            if (!doc.RootElement.TryGetProperty(nameof(ModelId), out _) &&
                p.Packs.FirstOrDefault(x => x.Name == "网络用语") is { } net)
            {
                int i = net.Entries.FindIndex(t => t is { Text: "Ciallo～", Spoken: "Ciallo", Pinyin: "", Standalone: "", Aliases: ["shailow"] });
                if (i >= 0)
                {
                    var before = net.Entries[i];
                    net.Entries[i] = WordPack.Greeting with { Effect = before.Effect, Boost = before.Boost };
                    try { net.Validate(); } catch (InvalidDataException) { net.Entries[i] = before; }
                }
            }
            p.ModelId = Audio.ModelCatalog.Resolve(p.ModelId).Id;
            p.CloudModelId = p.Cloud?.Id ?? "";
            p.Voices = LocalVoices.Clean(p.Packs, p.Voices);
            return p;
        }
        catch (JsonException) { return new(); }
    }

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
            File.Move(FileName + ".tmp", FileName, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { return false; }
    }
}
