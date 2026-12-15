using System.Text.RegularExpressions;

namespace VoxFloat.Audio;

internal static class SpeechPunctuation
{
    public static bool Hanzi(char c) => c is >= '\u3400' and <= '\u9fff';
    public static bool Chinese(string text) => text.Any(Hanzi);
    private static readonly Regex Question = new(
        @"(吗|呢|对吧|是不是|行不行|好不好|对不对|可不可以|有没有|能不能|多少钱|几点|哪里|哪儿|谁|什么|为什么|怎么了|什么意思|怎么回事)[啊呀吧]?$|" +
        @"^(怎么|为什么|哪儿|哪里|多少|请问|谁在|难道|你能不能)|" +
        @"^(what|when|who|whose|why|where|which|how)\b|" +
        @"^(is|are|do|does|did|will|would|can|could|should|have|has) (i|you|we|he|she|it|they|this|that|there|the)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Echo = new(
        @"^(真的|真的假的|这样|这样啊|是的|你确定|嗯|啊|诶|哦|really|right|sure|you mean|you sure|huh|okay|yeah)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Exclamation = new(
        @"^(哇|哇塞|天啊|天哪|我的天|太好了|太棒了|好厉害|小心|救命|wow\b|ouch\b|oh my (god|gosh)\b|amazing\b|watch out\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Filler = new(
        @"^(嗯|恩|唔|呃|啊|哦|哎|诶|噢|hm+|mm+|uh+|ah+|oh+|um+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex Incomplete = new(
        @"\b(a|an|the|this|my|your|our|their|to|of|in|on|at|before|after|with|as|for|from|very|little|and|or|but)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Clause = new(
        @"^\s*(?:(and|but|so|because|then|if|when|while|although|you|we|they|he|she)\b|然后|接下来|但是|不过|所以|刚才|现在|我们|大家)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool NeedsNextWord(ReadOnlySpan<char> text) => Incomplete.IsMatch(text);
    public static bool StartsClause(ReadOnlySpan<char> text) => Clause.IsMatch(text);

    private static readonly Regex Completed = new(
        @"(说完了|讲完了|做完了|结束了|准备好了|明白了|知道了|成功了|可以了|太好了|没问题了)$");

    public static bool EndsSentence(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        left = left.TrimEnd();
        right = right.TrimStart();
        if (left.IsEmpty || right.IsEmpty) return false;
        if ("。！？!?".Contains(left[^1])) return true;
        if (left[^1] == '.') return !(left.Length > 1 && char.IsDigit(left[^2]) && char.IsDigit(right[0]));
        if (left.Length < 2 || !Hanzi(left[^1]) || !Hanzi(right[0])) return false;
        // Don't interpret a repeated particle or a following interjection as a new sentence.
        if ("吗呢吧啊呀嘛啦哦哎哈".Contains(right[0])) return false;
        if (left[^1] is '吗' or '呢') return true;
        if (left[^1] == '了' && Completed.IsMatch(left) && !"的就再才".Contains(right[0])) return true;
        return left.Length >= 3 && "吧啦呀啊".Contains(left[^1]) &&
               ("我你他她咱您".Contains(right[0]) || StartsClause(right));
    }

    public static string Complete(string text, Inflection voice, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(text) || "。！？.?!，,—".Contains(text[^1])) return text;
        bool zh = Chinese(text);
        if (enabled)
        {
            if (voice.Sustained >= .54)
            {
                // A single held vowel can generate two identical tokens.
                string sound = zh && voice.SingleRun && text.Length == 2 && text[0] == text[1]
                    ? text[..1] : text;
                if (Filler.IsMatch(sound)) return (sound == "恩" ? "嗯" : sound) + (zh ? "——" : "—");
            }

            // Relative pitch and energy avoid fixed thresholds for individual speakers.
            // Mandarin lexical tones alone frequently rise, so require supporting cues.
            bool rises = voice.Semitones >= (zh ? 5.5 : 4.5);
            bool stressed = voice.GainDb >= 6 && voice.Semitones >= 3.5;
            bool asks = Question.IsMatch(text) || (rises && (stressed || Echo.IsMatch(text)));
            bool exclaims = Exclamation.IsMatch(text) || stressed;
            if (asks && exclaims) return text + (zh ? "？！" : "?!");
            if (asks) return text + (zh ? "？" : "?");
            if (exclaims) return text + (zh ? "！" : "!");
        }
        return text + (zh ? "。" : ".");
    }
}
