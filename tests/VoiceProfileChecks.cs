using System.IO;
using VoxFloat.Audio;

internal static class VoiceProfileChecks
{
    public static void Run()
    {
        static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("Voice profile check failed: " + what);
        }

        static void Reject(float[] audio, string what)
        {
            try { VoiceProfiles.Enroll(audio); }
            catch (InvalidDataException) { return; }
            throw new Exception("Voice profile enrollment accepted " + what);
        }

        // Synthetic syllables keep this check deterministic and independent of a microphone.
        int[] syllables = [310, 830, 410, 1100];
        var source = Phrase(syllables);
        var pause = new float[4800];
        var background = Noise(16000, .05f);
        Reject([], "empty input");
        Reject(new float[16000], "silence");
        Reject(new float[96001], "overlong input");
        Reject([..source, float.NaN], "non-finite input");
        Reject(Enumerable.Repeat(1f, 16000).ToArray(), "clipping");
        Reject(Phrase([220, 220, 220]), "steady tone");
        Reject(background, "stationary noise");
        Reject([..source, ..new float[11200], ..source], "two separate utterances");

        var reference = VoiceProfiles.Enroll(source);
        Check(reference.Length < 4096 && VoiceProfiles.IsValid(reference), "compact profile");
        var broken = Convert.FromBase64String(reference);
        broken[10] ^= 1;
        Check(!VoiceProfiles.IsValid(Convert.ToBase64String(broken)) &&
              !VoiceProfiles.IsValid(null) && !VoiceProfiles.IsValid("bad") &&
              !VoiceProfiles.IsValid(new string('A', 4097)), "corrupt or oversized profile");
        Check(VoiceProfiles.Compare(reference, reference) > .999 &&
              VoiceProfiles.Compare(reference, "bad") == 0, "exact and invalid comparison");

        var changed = Phrase(syllables, 2640, 1.02);
        var noise = Noise(changed.Length, .0004f);
        for (int i = 0; i < changed.Length; ++i) changed[i] = .55f * changed[i] + noise[i];
        var reverse = Phrase([1100, 410, 830, 310]);
        Check(VoiceProfiles.Compare(reference, VoiceProfiles.Enroll(changed)) > .84 &&
              VoiceProfiles.Compare(reference, VoiceProfiles.Enroll(reverse)) < .7,
              "speed, pitch, gain and noise tolerance with sequence sensitivity");

        VoiceProfiles empty = new([("broken", "bad"), ("", reference)]);
        Check(empty.Feed(source) == null && empty.Finish() == null, "ignore absent profiles");
        VoiceProfiles profiles = new([("Ciallo", reference), ("Ciallo", reference)]);
        var hits = Stream(profiles, [..pause, ..changed, ..pause, ..pause, ..source, ..pause]);
        Check(hits.Count == 2 && hits.All(h => h.Text == "Ciallo" && h.Score > .84) &&
              Math.Abs(hits[0].Start - .30) < .12 && Math.Abs(hits[0].End - .96) < .12 &&
              Math.Abs(hits[1].Start - 1.56) < .12 && profiles.Finish() == null,
              "one hit per occurrence with sample clock and long silence");
        profiles.Reset();
        Check(Stream(profiles, [..background, ..pause, ..reverse, ..pause, ..Phrase([310, 830, 410, 160])]).Count == 0,
              "reject unrelated background, reverse and similar prefix");
        profiles.Reset();
        _ = profiles.Feed(source[..(source.Length / 2)]);
        profiles.Reset();
        Check(Stream(profiles, source[(source.Length / 2)..]).Count == 0, "discard partial matches on reset");
        profiles.Reset();
        Check(profiles.Feed(source) == null && profiles.Finish() is { Start: < .12, Score: > .90 } &&
              profiles.Finish() == null, "flush the pending peak exactly once");
        VoiceProfiles ambiguous = new([("Ciallo", reference), ("Other", reference)]);
        Check(Stream(ambiguous, [..pause, ..source, ..pause]).Count == 0, "suppress ambiguous words");
    }

    private static List<VoiceMatch> Stream(VoiceProfiles profiles, float[] samples)
    {
        List<VoiceMatch> hits = [];
        // Deliberately use chunks unaligned to both the hop and window lengths.
        foreach (var chunk in samples.Chunk(571))
            if (profiles.Feed(chunk) is { } hit) hits.Add(hit);
        if (profiles.Finish() is { } final) hits.Add(final);
        return hits;
    }

    private static float[] Phrase(int[] frequencies, int duration = 2880, double pitch = 1)
    {
        var audio = new float[frequencies.Length * duration];
        for (int n = 0; n < frequencies.Length; ++n)
        for (int i = 0; i < duration; ++i)
        {
            double t = 2 * Math.PI * frequencies[n] * pitch * i / 16000;
            double gain = .1 * Math.Pow(Math.Sin(Math.PI * i / duration), .4);
            audio[n * duration + i] = (float)(gain * (Math.Sin(t) + .5 * Math.Sin(2 * t) + .14 * Math.Sin(3 * t)));
        }
        return audio;
    }

    private static float[] Noise(int length, float amplitude)
    {
        uint state = 42;
        var noise = new float[length];
        for (int i = 0; i < length; ++i)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            noise[i] = (float)((state / 2147483648d - 1) * amplitude);
        }
        return noise;
    }
}
