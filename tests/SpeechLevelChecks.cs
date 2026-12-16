using VoxFloat.Audio;

internal static class SpeechLevelChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("Speech level: " + what);
        }

        static float[] Tone(int ms, double gain) => Enumerable.Range(0, ms * 16)
            .Select(i => (float)(gain * Math.Sin(i * 2 * Math.PI * 200 / 16000))).ToArray();

        var meter = new SpeechLevel();
        meter.Observe([]);
        meter.Observe(new float[3200]);
        meter.Observe(Tone(200, .003));
        meter.Observe(Enumerable.Repeat(.1f, 3200).ToArray());
        Check(meter.Value == 0 && meter.Recent == 0, "silence, low background and DC offset");
        meter.Observe([float.NaN, float.PositiveInfinity, -1, 1]);
        meter.Observe(new float[956]);
        Check(meter.Value == 0 && meter.Recent == 0, "isolated click");

        meter.Observe(Tone(400, .012));
        var soft = meter.Value;
        meter.Observe(Tone(400, .055));
        var normal = meter.Value;
        meter.Observe(Tone(400, .4));
        var loud = meter.Value;
        Check(soft > 0 && soft < .2 && normal > soft + .25 && loud > normal + .3 && loud <= 1, "dynamic range");

        meter.Observe(new float[1600]);
        Check(meter.Value > .2 && meter.Value < loud * .7 && meter.Recent >= loud, "smooth release");
        meter.Observe(new float[6400]);
        Check(meter.Value < .02 && meter.Recent >= loud, "late caption compensation");
        meter.Observe(new float[1920]);
        Check(meter.Value == 0 && meter.Recent == 0, "silence settles and expires");

        float[] speech = [..Tone(91, .2), ..Tone(173, .8), ..new float[1105], ..Tone(83, .06)];
        var reference = new SpeechLevel();
        reference.Observe(speech);
        foreach (int packet in new[] { 1, 147, 320, 973, 1600 })
        {
            meter.Reset();
            foreach (var chunk in speech.Chunk(packet)) meter.Observe(chunk);
            Check(meter.Value == reference.Value && meter.Recent == reference.Recent, "packet size " + packet);
        }
        meter.Reset();
        meter.Observe(new float[960]);
        Check(meter.Value == 0 && meter.Recent == 0, "reset clears partial frames and delayed peaks");
        Console.WriteLine("PASS: speech loudness, click rejection, release, delayed peaks and packet independence");
    }
}
