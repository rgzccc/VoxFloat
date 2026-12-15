using VoxFloat.Vocabulary;

namespace VoxFloat.Audio;

/// <summary>Associate acoustic events with ASR segments on the input clock. A decoder
/// endpoint can occur while its encoder still holds the beginning of the next phrase.</summary>
internal sealed class PronunciationSession : IDisposable
{
    private readonly record struct Hit(string Word, double Start, double End, bool Personal, double Score = 1);
    private readonly Lexicon _words;
    private readonly VoiceProfiles? _profiles;
    private readonly KeywordDetector? _keywords;
    private readonly List<Hit> _hits = [];
    private readonly List<double> _active = [];
    private double _received, _origin, _decoded, _kwsStart, _lastVoice;
    private static readonly float[] LeadIn = new float[2560];
    private bool _running, _finished;
    private string[] _tokens = [];
    private float[] _times = [];
    internal bool Silent => (_profiles != null || _keywords != null) && _received > 0 && _lastVoice < _origin - .14;
    internal int Loaded => _keywords?.Loaded ?? 0;
    internal string? Warning { get; }

    internal PronunciationSession(SpeechOptions options)
    {
        _words = options.Vocabulary!;
        if (options.Voices is { Length: > 0 }) _profiles = new(options.Voices);
        if (!options.UseKeywords || !_words.Keywords.Any()) return;
        try
        {
            ModelCatalog.Kws.Verify();
            _keywords = new(ModelCatalog.Kws.Folder, _words.Keywords,
                (word, start, end) => _hits.Add(new(word, _kwsStart + start, _kwsStart + end, false)));
            if (Loaded == 0) Warning = "没有可用的关键词读法";
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Warning = "关键词检测不可用，请检查模型和读法";
        }
    }

    internal void Feed(float[] samples)
    {
        if (_profiles == null && _keywords == null) return;
        bool audible = false;
        for (int i = 0; i < samples.Length; i += 320)
        {
            double power = 0;
            int end = Math.Min(i + 320, samples.Length);
            for (int j = i; j < end; j++) power += samples[j] * samples[j];
            if (power / (end - i) < 1e-6) continue;
            _lastVoice = _received + end / 16000d;
            _active.Add(_lastVoice);
            audible = true;
        }
        if (_keywords != null)
        {
            if (!_running && audible)
            {
                _kwsStart = _received - .16;
                _keywords.Feed(LeadIn);
                _running = true;
            }
            if (_running) _keywords.Feed(samples);
            if (_running && _received - _lastVoice > .65)
            {
                _keywords.Finish();
                _keywords.Reset();
                _running = false;
            }
        }
        if (_profiles?.Feed(samples) is { } hit) _hits.Add(new(hit.Text, hit.Start, hit.End, true, hit.Score));
        _received += samples.Length / 16000d;
    }

    // Each pinned encoder consumes 32 frames (10 ms). Look-ahead remains queued
    // after Reset and must be available when the next sentence is decoded.
    internal void Advance() => _decoded += .32;

    internal void Finish()
    {
        _finished = true;
        if (_running) _keywords?.Finish();
        if (_profiles?.Finish() is { } hit) _hits.Add(new(hit.Text, hit.Start, hit.End, true, hit.Score));
    }

    internal bool InsideKeyword(double time) => _hits.Count != 0 && _hits.Any(hit =>
        _origin + time > hit.Start + .08 && _origin + time < hit.End + .10);

    internal void Align(string[] tokens, float[] times) { _tokens = tokens; _times = times; }

    internal void Endpoint()
    {
        _origin = _decoded;
        _active.RemoveAll(t => t <= _origin - .6);
        _tokens = [];
        _times = [];
    }

    // A consent boundary discards every frame, including encoder look-ahead.
    internal void Reset()
    {
        _hits.Clear();
        _active.Clear();
        _running = _finished = false;
        _received = _decoded = _origin = _kwsStart = _lastVoice = 0;
        _profiles?.Reset();
        _keywords?.Reset();
    }

    internal Transcript Apply(Transcript input, double from, double through, int offset, bool isolated)
    {
        var raw = input.Text;
        if (!input.Final || _hits.Count == 0)
            return _words.Apply(input, isolated: isolated) with { RawText = raw };
        var body = Lexicon.Body(raw);
        double left = _origin + from;
        double right = double.IsInfinity(through) ? (_finished ? double.MaxValue : _decoded) : _origin + through;
        List<Lexicon.SpanHit> evidence = [];
        foreach (var h in _hits.OrderByDescending(h => h.Personal))
        {
            double center = (h.Start + h.End) * .5;
            if (center < left - .5 || center >= right || !_words.Terms.TryGetValue(h.Word, out var term)) continue;
            if (Lexicon.Protected(body, term, isolated)) continue;
            bool full = body.Length <= 24 && _active.Any(t => t >= h.Start && t <= h.End) &&
                !_active.Any(t => t >= left && t < right && (t < h.Start - .30 || t > h.End + .25));
            // A short template in running speech can line up with part of an
            // unrelated word. Require a close match, or let KWS/text decide.
            if (h.Personal && !full && h.Score < (h.End - h.Start < .8 ? .92 : .87)) continue;
            var (start, end) = full ? (0, body.Length) : Locate(body, offset, h);
            (start, end) = _words.Refine(body, start, end, term);
            if (start < 0 || end <= start || evidence.Any(x => x.Start < end && x.End > start)) continue;
            evidence.Add(new(start, end, term, h.Personal ? "个人录音" : "声学关键词"));
        }
        _hits.RemoveAll(h => (h.Start + h.End) * .5 < right);
        return _words.Apply(input, evidence, isolated) with { RawText = raw };
    }

    // Align non-space characters, since Clean inserts spaces at language switches.
    // Refuse uncertain matches in a sentence rather than losing adjacent words.
    private (int, int) Locate(string body, int offset, Hit hit)
    {
        int start = -1, end = -1, cursor = 0, index = 0;
        if (_times.Length == _tokens.Length)
        for (int t = 0; t < _tokens.Length && cursor < body.Length; t++)
        {
            double at = _origin + _times[t];
            bool overlap = at >= hit.Start - .04 && at <= hit.End + .28;
            foreach (var c in _tokens[t])
            {
                if (index++ < offset || char.IsWhiteSpace(c)) continue;
                while (cursor < body.Length && char.IsWhiteSpace(body[cursor])) cursor++;
                if (cursor == body.Length) break;
                if (char.ToUpperInvariant(c) != char.ToUpperInvariant(body[cursor])) return (-1, -1);
                if (overlap)
                {
                    if (start < 0) start = cursor;
                    end = cursor + 1;
                }
                cursor++;
            }
        }
        if (start < 0) return (-1, -1);
        while (start > 0 && char.IsAsciiLetter(body[start - 1]) && char.IsAsciiLetter(body[start])) start--;
        while (end < body.Length && char.IsAsciiLetter(body[end - 1]) && char.IsAsciiLetter(body[end])) end++;
        int letters = body[start..end].Count(SpeechPunctuation.Hanzi);
        int limit = Math.Clamp((int)Math.Ceiling((hit.End - hit.Start) * 6), 2, 12);
        if (letters > limit || end - start > 32) return (-1, -1);
        if ((start != 0 || end != body.Length) && letters == 1 && !hit.Personal) return (-1, -1);
        return (start, end);
    }

    internal Transcript? Missing()
    {
        // A short exclamation can be absent from the transcription altogether.
        var hit = _hits.Where(h => _finished || h.End < _decoded - .5).OrderByDescending(h => h.Personal).FirstOrDefault();
        _hits.RemoveAll(h => _finished || h.End < _decoded - .5);
        if (hit.Word == null || !_words.Terms.TryGetValue(hit.Word, out var term)) return null;
        WordMark[]? marks = term.Effect == WordEffect.None ? null : [new(0, term.Text.Length, term.Effect)];
        return new Transcript(term.Text, true, marks)
        {
            RawText = "", HitReason = hit.Personal ? "个人录音" : "声学关键词", Matched = term.Text
        };
    }

    public void Dispose() => _keywords?.Dispose();
}
