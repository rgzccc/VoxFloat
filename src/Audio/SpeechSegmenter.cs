namespace VoxFloat.Audio;

/// <summary>Per-session preferences. A reading break does not reset the acoustic model.</summary>
internal sealed record SpeechOptions(double PauseSeconds = .65, double MaxSeconds = 6,
                                     bool Intonation = true, bool Accurate = true, string Hotwords = "");

/// <summary>
/// The streaming recognizer emits cumulative hypotheses. Commit at a new word boundary
/// when speech runs on, retaining the model's prior context until a natural endpoint.
/// </summary>
internal sealed class SpeechSegmenter(SpeechOptions options, Action<Transcript> publish)
{
    private readonly double _max = Math.Clamp(options.MaxSeconds, 3, 15);
    private readonly VoiceContour? _contour = options.Intonation ? new VoiceContour() : null;
    private string _committed = "";
    private string _open = "";
    private string _lastHold = "";
    private int _visibleThrough;
    private double _boundary, _seconds;
    public bool HasPending => _open.Length > 0;

    public void Observe(float[] samples)
    {
        _seconds += samples.Length / 16000.0;
        _contour?.Observe(samples);
    }

    public void Update(string text, string[] tokens, float[] stamps, bool endpoint)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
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

            if (!endpoint && offset < text.Length)
            {
                var (next, boundary) = FindBreak(text, offset, tokens, stamps, first, aligned);
                if (next > offset)
                {
                    string closed = SpeechDecoder.Clean(text[offset..next]);
                    if (closed.Length > 0)
                    {
                        publish(new(closed + (SpeechPunctuation.Chinese(closed) ? "，" : ","), true));
                        _committed = text[..next];
                        _boundary = boundary;
                        offset = next;
                        _open = "";
                    }
                }
            }

            _visibleThrough = text.Length;
            var fragment = SpeechDecoder.Clean(text[offset..]);
            // After a native reset the decoder can repeat the previous long filler
            // on the next silent frame. Never suppress an actual second voiced sound.
            bool echo = _contour?.HasVoicing == false && fragment == _lastHold;
            if (!echo && fragment.Length != 0 && fragment != _open)
            {
                _open = fragment;
                if (!endpoint) publish(new(fragment, false));
            }
        }
        if (endpoint) Finish();
    }

    private (int Offset, double Time) FindBreak(string text, int offset, string[] tokens, float[] stamps,
                                               int first, bool aligned)
    {
        // Never move a word that was already drawn to the next animated phrase.
        int begin = Math.Max(offset + 1, _visibleThrough);
        if (aligned)
        {
            int next = offset;
            for (int i = first + 1; i < tokens.Length; i++)
            {
                next += tokens[i - 1].Length;
                if (next < begin || !CanBreak(text, next)) continue;
                double elapsed = stamps[i] - stamps[first];
                double gap = stamps[i] - stamps[i - 1];
                // Prefer natural gaps in the final quarter. Allow a few extra syllables
                // in rapid Mandarin to avoid a comma in the middle of a compound.
                if (elapsed < _max * .75) continue;
                bool hanzi = SpeechPunctuation.Hanzi(text[next - 1]) && SpeechPunctuation.Hanzi(text[next]);
                if (elapsed < _max + .45)
                {
                    if (hanzi && (gap < .26 || text[next - 1] == text[next] || "的得着过了吗呢吧呀么".Contains(text[next])))
                        continue;
                    if (!hanzi && SpeechPunctuation.NeedsNextWord(text.AsSpan(offset, next - offset))) continue;
                }
                if (elapsed < _max && gap < .39 && !SpeechPunctuation.StartsClause(text.AsSpan(next))) continue;
                return (next, (stamps[i - 1] + stamps[i]) * .5);
            }
        }
        else if (_seconds - _boundary >= _max)
        {
            // Some recognizers normalize text independently of the subword list.
            // Keep their text intact and use the input sample clock as a fallback.
            for (int i = begin; i < text.Length; i++)
                if (CanBreak(text, i)) return (i, _seconds);
        }
        return default;
    }

    private static bool CanBreak(string s, int at)
    {
        if (at <= 0 || at >= s.Length) return false;
        char left = s[at - 1], right = s[at];
        if (char.IsHighSurrogate(left) || char.IsLowSurrogate(right)) return false;
        return char.IsWhiteSpace(right) || char.IsWhiteSpace(left) ||
               SpeechPunctuation.Hanzi(left) || SpeechPunctuation.Hanzi(right);
    }

    public void Finish()
    {
        _lastHold = "";
        if (_open.Length > 0)
        {
            var contour = _contour?.Summary(_boundary) ?? default;
            string final = SpeechPunctuation.Complete(_open, contour, options.Intonation);
            if (final.EndsWith('—')) _lastHold = final.TrimEnd('—');
            publish(new(final, true));
        }
        _committed = _open = "";
        _visibleThrough = 0;
        _boundary = _seconds = 0;
        _contour?.Reset();
    }
}
