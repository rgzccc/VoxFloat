using System.Text.Json;
using System.Windows.Media;
using VoxFloat;
using VoxFloat.Views;

internal static class PreferenceChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Preferences: " + message);
        }

        var legacy = Preferences.Parse("""{"Animated":false,"Ink":3,"Size":48,"Hold":2.2,"SystemAudio":true,"OutputId":"legacy"}""");
        Check(legacy.StyleId == "classic" && legacy.FillMode == "solid" && legacy.PrimaryColor == "#A3F1FF" && !legacy.LightFace
            && legacy.Hold == 2.2 && legacy.Size == 48 && legacy.ActiveDevice == "legacy", "0.1 migration");
        var p = Preferences.Parse("""
            {"StyleId":"missing","FillMode":"invalid","OutlineColor":null,"Gravity":-1,"PrimaryColor":"#GGGGGG",
             "FollowMouse":true,"MaxChars":56,"Hold":0,"PauseSeconds":1.8,"MaxSeconds":2,"Corrections":"invalid"}
            """);
        Check(p.Animated && p.FillMode == "vertical" && p.OutlineColor == "#FFFFFF" && p.PrimaryColor == new Preferences().PrimaryColor
            && p.Gravity == .3 && p.MaxChars == 42 && p.Hold == .2 && p.PauseSeconds == 1.5 && p.MaxSeconds == 2
            && p.Corrections == "", "sanitize");
        Check(legacy.MaxSeconds == 3 && Preferences.Parse("""{"MaxSeconds":0.4}""").MaxSeconds == 1
            && Preferences.Parse("""{"MaxSeconds":6}""").MaxSeconds == 6
            && Preferences.Parse("""{"MaxSeconds":20}""").MaxSeconds == 15, "continuous speech range");
        Check(legacy.Cloud == null && !legacy.CloudTerms && legacy.CloudFallback, "offline defaults on upgrade");
        var provider = VoxFloat.Audio.Cloud.CloudCatalog.Providers[0];
        var selected = new Preferences { CloudModelId = provider.Id, CloudTerms = true, CloudFallback = false };
        var settings = JsonSerializer.Serialize(selected);
        var cloud = Preferences.Parse(settings);
        Check(cloud.Cloud == provider && cloud.CloudTerms && !cloud.CloudFallback &&
            !settings.Contains(provider.CredentialId) && !settings.Contains("ApiKey") &&
            Preferences.Parse("""{"CloudModelId":"https://example.invalid/"}""").Cloud == null,
            "registered cloud model only, no credential in preferences");
        var endpoint = new Preferences { ObsPort = 52378 };
        string key = endpoint.ObsKey();
        var savedEndpoint = JsonSerializer.Serialize(endpoint);
        var restored = Preferences.Parse(savedEndpoint);
        Check(!savedEndpoint.Contains(key) && restored.ObsKey() == key && restored.ObsPort == 52378,
            "stable OBS address with protected secret");
        Check(Preferences.Parse("""{"ObsPort":-1,"ObsSecret":"corrupted"}""") is { ObsPort: 0 } bad &&
            bad.ObsKey().Length == 32, "recover broken OBS settings");
        Check(!legacy.VoiceSize && legacy.VoiceGrowth == .30 &&
            Preferences.Parse("""{"VoiceGrowth":0}""").VoiceGrowth == .05 &&
            Preferences.Parse("""{"VoiceGrowth":1}""").VoiceGrowth == .50, "volume scale opt-in and bounds");
        p.VoiceSize = true;
        p.VoiceGrowth = .35;
        p.MaxSeconds = 1.5;
        p.Corrections = "浮岩=浮言\ncat=猫";
        var copy = Preferences.Parse(JsonSerializer.Serialize(p));
        Check(copy.VoiceSize && copy.VoiceGrowth == .35, "volume settings round trip");
        Check(copy.FollowMouse && copy.Corrections == p.Corrections && copy.MaxSeconds == 1.5, "settings round trip");
        Check(Preferences.Parse("{").MaxChars == new Preferences().MaxChars, "broken config");
        Check(Preferences.Parse("null").Packs.Count == 3, "null config");
        Check(ColorField.FromHsv(.5, 1, 1) == Colors.Cyan && ColorField.FromHsv(1, 1, 1) == Colors.Red
            && ColorField.FromHsv(.25, .45, 0) == Colors.Black, "HSV picker");
        Check(WordCorrections.TryParse("浮岩=浮言\r\n浮岩软件=VoxFloat\n浮言=测试\ncat=猫\nc++=C++", out var rules, out _),
            "valid corrections");
        Check(rules.Apply("浮岩，浮岩软件，Cat cats C++") == "浮言，VoxFloat，猫 cats C++", "single pass, longest phrase, word boundary");
        Check(!WordCorrections.TryParse("a=b\nA=c", out _, out _) &&
              !WordCorrections.TryParse("a=", out _, out _), "invalid corrections");
        Console.WriteLine("PASS: migration, ranges, HSV colors and custom corrections");
    }
}
