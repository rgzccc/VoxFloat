using System.Security.Cryptography;
using System.Text.Json;
using VoxFloat.Audio;

namespace VoxFloat.Vocabulary;

// Template keys cannot be forged by including a separator in a pack or term name.
internal static class LocalVoices
{
    // User-scoped Windows data protection. A copied settings file cannot enroll
    // another user, and damaged templates never invalidate unrelated preferences.
    internal static string? Protect(Dictionary<string, string[]> voices)
    {
        if (voices.Count == 0) return null;
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(voices);
        try { return Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static Dictionary<string, string[]> Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 2 * 1024 * 1024) return [];
        try
        {
            byte[] bytes = ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser);
            try { return JsonSerializer.Deserialize<Dictionary<string, string[]>>(bytes) ?? []; }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException) { return []; }
    }

    internal static string Key(string pack, string term) => pack + "\n" + term;

    internal static Dictionary<string, string[]> Clean(IEnumerable<WordPack> packs, Dictionary<string, string[]>? source)
    {
        Dictionary<string, string[]> result = [];
        if (source == null || source.Count == 0) return result;
        foreach (var pack in packs)
        foreach (var term in pack.Entries)
        {
            var key = Key(pack.Name, term.Text);
            if (!source.TryGetValue(key, out var samples) || samples == null) continue;
            var valid = samples.Take(VoiceProfiles.MaxTemplates).Where(VoiceProfiles.IsValid).ToArray();
            if (valid.Length != 0) result[key] = valid;
            if (result.Count >= VoiceProfiles.MaxWords) return result;
        }
        return result;
    }

    internal static IEnumerable<(string Text, string Template)> Active(IEnumerable<WordPack> packs, Dictionary<string, string[]> voices)
    {
        foreach (var pack in packs.Where(p => p.Enabled))
        foreach (var term in pack.Entries)
        foreach (string sample in voices.GetValueOrDefault(Key(pack.Name, term.Text)) ?? [])
            yield return (term.Text, sample);
    }
}
