using System.Globalization;

namespace VoxFloat.Audio.Cloud;

internal sealed record CloudWord(string Text, bool Fixed, int BeginMs, int EndMs);
internal sealed record CloudSentence(int Id, string Text, bool Final, CloudWord[] Words);

/// <summary>Turn cumulative revisions into one mutable caption and immutable reading breaks.</summary>
internal sealed class CloudCaptions(SpeechOptions options, Action<Transcript> publish)
{
    private double _maxMs = SpeechOptions.ClampSeconds(options.MaxSeconds) * 1000;
    private int _id = -1, _resumeMs;
    private bool _closed, _finished;
    private string _prefix = "", _open = "";

    internal void SetMaxSeconds(double value) => Volatile.Write(ref _maxMs, SpeechOptions.ClampSeconds(value) * 1000);

    internal void Update(CloudSentence sentence)
    {
        if (_finished || sentence.Id < _id || sentence.Id == _id && _closed) return;
        if (sentence.Id != _id)
        {
            Close();
            _id = sentence.Id;
            _closed = false;
            _prefix = "";
        }

        string text = sentence.Text.Trim();
        if (text.Length > 0) Revise(text, sentence.Words, sentence.Final);
        if (sentence.Final) Close();
    }

    private void Revise(string text, CloudWord[] words, bool final)
    {
        // Keep the original casing, punctuation and spaces. Word metadata is only
        // a guide to where we can safely cut the provider's display string.
        int[] starts = Align(text, words);
        int first = 0, offset = _prefix.Length;
        if (text.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase))
        {
            while (offset < text.Length && char.IsWhiteSpace(text[offset])) ++offset;
            while (first < starts.Length && starts[first] < offset) ++first;
        }
        else
        {
            // A final revision can reformat even fixed words. If we cannot
            // locate the tail, retain the last partial instead of replaying it.
            while (first < starts.Length && words[first].BeginMs < _resumeMs) ++first;
            if (first == 0 || first == starts.Length) return;
            offset = starts[first];
            _prefix = text[..offset].TrimEnd();
        }

        int visible = offset + _open.Length;
        double limit = Volatile.Read(ref _maxMs);
        for (int i = first + 1; i < starts.Length; ++i)
        {
            var previous = words[i - 1];
            if (!final && !previous.Fixed) break;
            int cut = starts[i];
            // Prefer a new boundary after all visible words. If stability lags
            // behind the partials, the last fixed word is the only safe choice.
            if (cut < visible && (final || words[i].Fixed)) continue;
            int nextMs = words[i].BeginMs;
            if (nextMs - words[first].BeginMs < limit || nextMs == previous.BeginMs || !CanBreak(text, cut)) continue;
            Publish(text[offset..cut].Trim(), true, false);
            _prefix = text[..cut].TrimEnd();
            int endMs = Math.Clamp(previous.EndMs, previous.BeginMs, nextMs);
            _resumeMs = nextMs - (nextMs - endMs) / 2;
            _open = "";
            first = i;
            offset = cut;
        }

        string tail = text[offset..].Trim();
        if (tail == _open) return;
        if (tail.Length == 0)
        {
            // The provider explicitly revised back to the already committed prefix.
            // Discard its draft; never turn a deleted word into a history entry.
            _open = "";
            publish(new Transcript("", true) { Withdrawn = true });
            return;
        }
        _open = tail;
        if (!final) Publish(tail, false, false);
    }

    private static int[] Align(string text, CloudWord[] words)
    {
        if (words.Length == 0) return [];
        var starts = new int[words.Length];
        int cursor = 0;
        for (int i = 0; i < words.Length; ++i)
        {
            var word = words[i];
            var token = word.Text.AsSpan().Trim();
            while (cursor < text.Length && char.IsWhiteSpace(text[cursor])) ++cursor;
            if (token.IsEmpty || !text.AsSpan(cursor).StartsWith(token, StringComparison.OrdinalIgnoreCase)
                || word.BeginMs < 0 || i > 0 && word.BeginMs < words[i - 1].BeginMs) return [];
            starts[i] = cursor;
            cursor += token.Length;
        }
        return starts;
    }

    private static bool CanBreak(string text, int at)
    {
        char left = text[at - 1], right = text[at];
        if ("。！？!?，,.;；:：、…".Contains(right) || StringInfo.GetNextTextElementLength(text.AsSpan(at - 1)) > 1)
            return false;
        return char.IsWhiteSpace(left) || SpeechPunctuation.Hanzi(left) || SpeechPunctuation.Hanzi(right)
            || "。！？!?，,;；:：、…".Contains(left);
    }

    private void Publish(string text, bool final, bool isolated)
    {
        var result = new Transcript(text, final);
        if (options.Vocabulary is { } words)
            result = words.Apply(result, isolated: isolated) with { RawText = text };
        publish(result);
    }

    private void Close()
    {
        if (_open.Length != 0) Publish(_open, true, _prefix.Length == 0);
        _open = "";
        _closed = true;
    }

    internal void Finish()
    {
        _finished = true;
        Close();
    }
}
