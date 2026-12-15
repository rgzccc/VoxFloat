using VoxFloat.Vocabulary;

namespace VoxFloat.Audio;

/// <summary>Per-session preferences. A reading break does not reset the acoustic model.</summary>
internal sealed record SpeechOptions(double PauseSeconds = .65, double MaxSeconds = SpeechOptions.DefaultSeconds,
                                     bool Intonation = true, bool Accurate = true, string Hotwords = "",
                                     string ModelId = ModelCatalog.DefaultId, bool UseKeywords = false,
                                     Lexicon? Vocabulary = null, (string Text, string Template)[]? Voices = null)
{
    public const double DefaultSeconds = 3;
    public static double ClampSeconds(double value) => Math.Clamp(value, 1, 15);
}

/// <summary>
/// The streaming recognizer emits cumulative hypotheses. Commit at a new word boundary
/// when speech runs on, retaining the model's prior context until a natural endpoint.
/// </summary>
internal sealed class SpeechSegmenter(SpeechOptions options, Action<Transcript> publish, PronunciationSession? words = null)
{
    private double _max = SpeechOptions.ClampSeconds(options.MaxSeconds);
    private readonly SpeechPauses _pauses = new();
    private readonly VoiceContour? _contour = options.Intonation ? new VoiceContour() : null;
    private string _committed = "";
    private string _open = "";
    private string _lastHold = "", _previous = "";
    private bool _lastCorrected;
    private int _visibleThrough;
    private double _boundary, _seconds;
    public bool HasPending => _open.Length > 0;

    public void SetMaxSeconds(double seconds) => _max = SpeechOptions.ClampSeconds(seconds);

    public void Observe(float[] samples)
    {
        _seconds += samples.Length / 16000.0;
        _pauses.Observe(samples);
        _contour?.Observe(samples);
    }

    public void Update(string text, string[] tokens, float[] stamps, bool endpoint)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (tokens.Length == stamps.Length && tokens.Any(t => t.StartsWith("<0x", StringComparison.Ordinal)))
                (tokens, stamps) = MergeBytes(tokens, stamps);
            words?.Align(tokens, stamps);
            bool aligned = tokens.Length > 0 && tokens.Length == stamps.Length &&
                           stamps[^1] > stamps[0] && string.Concat(tokens) == text;
            int offset = Math.Min(_committed.Length, text.Length);
            int first = 0;
            if (aligned && offset > 0)
            {
                int length = 0;
                if (text.StartsWith(_committed, StringComparison.Ordinal))
                {
                    while (first < tokens.Length && length < offset) length += tokens[first++].Length;
                    aligned = length == offset;
                }
                else
                {
                    // A wider beam can revise a sealed word. Re-align by timestamp.
                    while (first < tokens.Length && (stamps[first] < _boundary || !CanBreak(text, length)))
                        length += tokens[first++].Length;
                    offset = length;
                }
            }

            // A decoder step (including the last one) can deliver multiple sentences.
            while (offset < text.Length)
            {
                var cut = FindBreak(text, offset, tokens, stamps, first, aligned);
                if (cut.Offset <= offset) break;
                string closed = SpeechDecoder.Clean(text[offset..cut.Offset]);
                if (closed.Length == 0) break;
                if (cut.Sentence)
                    closed = SpeechPunctuation.Complete(closed, _contour?.Summary(_boundary, cut.Time) ?? default,
                        options.Intonation);
                else if (!"。，！？,.?!；;".Contains(closed[^1]))
                    closed += SpeechPunctuation.Chinese(closed) ? "，" : ",";
                publish(words?.Apply(new(closed, true), _boundary, cut.Time, offset, false) ?? new(closed, true));
                _committed = text[..cut.Offset];
                _boundary = cut.Time;
                first = cut.Token;
                offset = cut.Offset;
                _open = "";
            }

            _visibleThrough = text.Length;
            var fragment = SpeechDecoder.Clean(text[offset..]);
            // After a native reset the decoder can repeat the previous long filler
            // on the next silent frame. Never suppress an actual second voiced sound.
            bool echo = _contour?.HasVoicing == false && fragment == _lastHold ||
                        words?.Silent == true && fragment.Length <= 2 &&
                        (_lastCorrected || _previous.EndsWith(fragment, StringComparison.Ordinal));
            if (!echo && fragment.Length != 0 && fragment != _open)
            {
                _open = fragment;
                if (!endpoint) publish(words?.Apply(new(fragment, false), _boundary, _seconds, offset, false) ?? new(fragment, false));
            }
        }
        if (endpoint) Finish();
    }

    // The Mandarin pack uses byte fallback for some Hanzi. Keep one timestamp per
    // decoded character so a reading break can never split the UTF-8 sequence.
    private static (string[], float[]) MergeBytes(string[] tokens, float[] stamps)
    {
        List<string> merged = [];
        List<float> times = [];
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < tokens.Length; i++)
        {
            times.Add(stamps[i]);
            int n = 0;
            while (n < bytes.Length && i + n < tokens.Length && tokens[i + n] is { Length: 6 } t
                && t.StartsWith("<0x", StringComparison.Ordinal) && t[5] == '>' &&
                byte.TryParse(t.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out bytes[n]))
            {
                n++;
                if (System.Text.Rune.DecodeFromUtf8(bytes[..n], out var rune, out _) != System.Buffers.OperationStatus.Done)
                    continue;
                merged.Add(rune.ToString());
                i += n - 1;
                break;
            }
            if (merged.Count != times.Count) merged.Add(tokens[i]);
        }
        return (merged.ToArray(), times.ToArray());
    }

    private readonly record struct Break(int Offset, int Token, double Time, bool Sentence);

    private Break FindBreak(string text, int offset, string[] tokens, float[] stamps, int first, bool aligned)
    {
        // Never send a word that was already painted to the next animated phrase.
        int begin = Math.Max(offset + 1, _visibleThrough);
        int next = aligned ? offset : begin - 1;
        int limit = aligned ? tokens.Length : text.Length;
        for (int i = aligned ? first + 1 : begin; i < limit; i++)
        {
            next += aligned ? tokens[i - 1].Length : 1;
            if (next < begin || !CanBreak(text, next)) continue;
            var left = text.AsSpan(offset, next - offset).Trim();
            var right = text.AsSpan(next).TrimStart();
            if (left.IsEmpty || right.IsEmpty) continue;
            double time = aligned ? (stamps[i - 1] + stamps[i]) * .5 : _seconds;
            double elapsed = aligned ? stamps[i] - stamps[first] : _seconds - _boundary;
            if (aligned && words?.InsideKeyword(time) == true) continue;
            if (SpeechPunctuation.EndsSentence(left, right)) return new(next, i, time, true);

            bool hanzi = SpeechPunctuation.Hanzi(left[^1]) && SpeechPunctuation.Hanzi(right[0]);
            bool linked = hanzi ? left[^1] == right[0] || "的得着过了吗呢吧呀么".Contains(right[0])
                || "的得把被在给从向和与很也就都".Contains(left[^1]) : SpeechPunctuation.NeedsNextWord(left);
            bool clause = SpeechPunctuation.StartsClause(right);
            if (aligned && !linked && left.Length >= 2)
            {
                double pause = _pauses.Between(stamps[i - 1], stamps[i]);
                double threshold = Math.Clamp(options.PauseSeconds * .45, .18, .40);
                if (pause >= threshold || pause >= .16 && clause)
                    return new(next, i, time, true);
            }

            // Width and wrapping vary per surface. Only speech and timing may
            // finalize a transcript for history, vocabulary and room delivery.
            bool due = elapsed >= _max && (aligned || _visibleThrough > offset);
            if (!due && !(aligned && clause && elapsed >= _max * .75)) continue;
            // At a language switch the first Hanzi is often revised by the next
            // syllable. Don't seal it alone just because the timer elapsed.
            if (hanzi && left.Length > 1 && !SpeechPunctuation.Hanzi(left[^2]) && !clause) continue;
            if (aligned && elapsed < _max + .32 &&
                (linked || hanzi && !clause && stamps[i] - stamps[i - 1] < .18)) continue;
            return new(next, i, time, false);
        }
        return default;
    }

    private static bool CanBreak(string s, int at)
    {
        if (at <= 0 || at >= s.Length) return false;
        char left = s[at - 1], right = s[at];
        if (char.IsHighSurrogate(left) || char.IsLowSurrogate(right) || char.IsWhiteSpace(left)
            || "。！？!?，,.;；".Contains(right)) return false;
        return char.IsWhiteSpace(right) || "。！？!?".Contains(left) ||
               SpeechPunctuation.Hanzi(left) || SpeechPunctuation.Hanzi(right);
    }

    public void Finish()
    {
        _lastHold = "";
        _lastCorrected = false;
        if (_open.Length > 0)
        {
            var contour = _contour?.Summary(_boundary) ?? default;
            string final = SpeechPunctuation.Complete(_open, contour, options.Intonation);
            if (final.EndsWith('—')) _lastHold = final.TrimEnd('—');
            var transcript = words?.Apply(new(final, true), _boundary, double.PositiveInfinity,
                _committed.Length, _committed.Length == 0) ?? new(final, true);
            _lastCorrected = transcript.Matched != null;
            publish(transcript);
        }
        else if (_committed.Length == 0 && words?.Missing() is { } detected) publish(detected);
        words?.Endpoint();
        _previous = _open;
        _committed = _open = "";
        _visibleThrough = 0;
        _boundary = _seconds = 0;
        _pauses.Reset();
        _contour?.Reset();
    }
}
