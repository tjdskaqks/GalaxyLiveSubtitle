using System.Collections.Frozen;

namespace GalaxyLiveSubtitle.Core.Inference;

/// <summary>
/// Curated zero-latency (0ms) spoken phrase dictionary for ultra-frequent conversational reactions
/// across Japanese, English, and Chinese video streams. Bypassed automatically whenever a user
/// glossary is configured so custom terminology overrides always win.
/// </summary>
public static class CommonSubtitlePhraseBank
{
    private static readonly FrozenDictionary<(DetectedLanguage Language, string NormalizedSource), string> Phrases =
        BuildDictionary();

    public static int Count => Phrases.Count;

    public static bool TryTranslate(
        DetectedLanguage language,
        string? sourceText,
        out string koreanTranslation)
    {
        if (string.IsNullOrWhiteSpace(sourceText))
        {
            koreanTranslation = string.Empty;
            return false;
        }

        var normalized = TranslationLruCache.NormalizeSourceText(sourceText);
        if (normalized.Length == 0 || normalized.Length > 32)
        {
            koreanTranslation = string.Empty;
            return false;
        }

        if (Phrases.TryGetValue((language, normalized), out var translated))
        {
            koreanTranslation = translated;
            return true;
        }

        koreanTranslation = string.Empty;
        return false;
    }

    private static FrozenDictionary<(DetectedLanguage, string), string> BuildDictionary()
    {
        var map = new Dictionary<(DetectedLanguage, string), string>();

        void Add(DetectedLanguage lang, string source, string korean)
        {
            var normalized = TranslationLruCache.NormalizeSourceText(source);
            if (normalized.Length > 0)
            {
                map[(lang, normalized)] = korean;
            }
        }

        // Japanese (~60 unambiguous high-frequency spoken video phrases)
        Add(DetectedLanguage.Ja, "ありがとう", "고마워요");
        Add(DetectedLanguage.Ja, "ありがとうございます", "감사합니다");
        Add(DetectedLanguage.Ja, "ありがとうございました", "감사했습니다");
        Add(DetectedLanguage.Ja, "すみません", "죄송합니다");
        Add(DetectedLanguage.Ja, "ごめんなさい", "미안해요");
        Add(DetectedLanguage.Ja, "ごめん", "미안");
        Add(DetectedLanguage.Ja, "おはようございます", "좋은 아침이에요");
        Add(DetectedLanguage.Ja, "おはよう", "안녕");
        Add(DetectedLanguage.Ja, "こんにちは", "안녕하세요");
        Add(DetectedLanguage.Ja, "こんばんは", "안녕하세요");
        Add(DetectedLanguage.Ja, "おやすみなさい", "잘 자요");
        Add(DetectedLanguage.Ja, "おやすみ", "잘 자");
        Add(DetectedLanguage.Ja, "お疲れ様です", "수고하셨습니다");
        Add(DetectedLanguage.Ja, "お疲れ様でした", "수고하셨습니다");
        Add(DetectedLanguage.Ja, "お願いします", "부탁드립니다");
        Add(DetectedLanguage.Ja, "よろしくお願いします", "잘 부탁드립니다");
        Add(DetectedLanguage.Ja, "わかりました", "알겠습니다");
        Add(DetectedLanguage.Ja, "分かりました", "알겠습니다");
        Add(DetectedLanguage.Ja, "わかった", "알겠어");
        Add(DetectedLanguage.Ja, "大丈夫", "괜찮아");
        Add(DetectedLanguage.Ja, "大丈夫です", "괜찮아요");
        Add(DetectedLanguage.Ja, "大丈夫ですか", "괜찮으세요?");
        Add(DetectedLanguage.Ja, "すごい", "대단해");
        Add(DetectedLanguage.Ja, "すごいです", "대단해요");
        Add(DetectedLanguage.Ja, "すごいね", "대단하네");
        Add(DetectedLanguage.Ja, "やばい", "대박");
        Add(DetectedLanguage.Ja, "マジで", "진짜로?");
        Add(DetectedLanguage.Ja, "本当", "진짜?");
        Add(DetectedLanguage.Ja, "本当に", "정말로");
        Add(DetectedLanguage.Ja, "本当ですか", "정말인가요?");
        Add(DetectedLanguage.Ja, "なるほど", "그렇구나");
        Add(DetectedLanguage.Ja, "なるほどね", "그렇구나");
        Add(DetectedLanguage.Ja, "ちょっと待って", "잠깐만 기다려");
        Add(DetectedLanguage.Ja, "ちょっと待ってください", "잠깐만 기다려 주세요");
        Add(DetectedLanguage.Ja, "待って", "잠깐만");
        Add(DetectedLanguage.Ja, "いいですね", "좋네요");
        Add(DetectedLanguage.Ja, "いいですよ", "좋아요");
        Add(DetectedLanguage.Ja, "かわいい", "귀여워");
        Add(DetectedLanguage.Ja, "おいしい", "맛있어");
        Add(DetectedLanguage.Ja, "おいしいです", "맛있어요");
        Add(DetectedLanguage.Ja, "うまい", "맛있다");
        Add(DetectedLanguage.Ja, "なんで", "왜?");
        Add(DetectedLanguage.Ja, "どうして", "왜?");
        Add(DetectedLanguage.Ja, "何これ", "이게 뭐야?");
        Add(DetectedLanguage.Ja, "行こう", "가자");
        Add(DetectedLanguage.Ja, "行きましょう", "갑시다");
        Add(DetectedLanguage.Ja, "助けて", "도와줘");
        Add(DetectedLanguage.Ja, "気をつけて", "조심해");
        Add(DetectedLanguage.Ja, "よかった", "다행이다");
        Add(DetectedLanguage.Ja, "もちろん", "물론이지");
        Add(DetectedLanguage.Ja, "そうです", "맞아요");
        Add(DetectedLanguage.Ja, "そうですね", "그렇네요");
        Add(DetectedLanguage.Ja, "そうだね", "그렇네");
        Add(DetectedLanguage.Ja, "そうそう", "맞아 맞아");
        Add(DetectedLanguage.Ja, "はい", "네");
        Add(DetectedLanguage.Ja, "いいえ", "아니요");
        Add(DetectedLanguage.Ja, "バイバイ", "바이바이");
        Add(DetectedLanguage.Ja, "じゃあね", "잘 가");
        Add(DetectedLanguage.Ja, "またね", "또 봐");
        Add(DetectedLanguage.Ja, "ただいま", "다녀왔습니다");
        Add(DetectedLanguage.Ja, "おかえり", "어서 와");
        Add(DetectedLanguage.Ja, "いただきます", "잘 먹겠습니다");
        Add(DetectedLanguage.Ja, "ごちそうさまでした", "잘 먹었습니다");

        // English (~35 unambiguous high-frequency spoken video phrases)
        Add(DetectedLanguage.En, "thank you", "고마워요");
        Add(DetectedLanguage.En, "thank you so much", "정말 감사합니다");
        Add(DetectedLanguage.En, "thanks", "고마워요");
        Add(DetectedLanguage.En, "thanks a lot", "정말 고마워요");
        Add(DetectedLanguage.En, "you're welcome", "천만에요");
        Add(DetectedLanguage.En, "excuse me", "실례합니다");
        Add(DetectedLanguage.En, "i'm sorry", "죄송해요");
        Add(DetectedLanguage.En, "sorry", "미안해요");
        Add(DetectedLanguage.En, "no problem", "문제없어요");
        Add(DetectedLanguage.En, "of course", "물론이죠");
        Add(DetectedLanguage.En, "wait a second", "잠깐만요");
        Add(DetectedLanguage.En, "wait a minute", "잠시만요");
        Add(DetectedLanguage.En, "one second", "잠깐만요");
        Add(DetectedLanguage.En, "oh my god", "세상에");
        Add(DetectedLanguage.En, "no way", "말도 안 돼");
        Add(DetectedLanguage.En, "are you okay", "괜찮아요?");
        Add(DetectedLanguage.En, "are you sure", "확실해요?");
        Add(DetectedLanguage.En, "i see", "알겠어요");
        Add(DetectedLanguage.En, "got it", "알았어요");
        Add(DetectedLanguage.En, "i understand", "이해했어요");
        Add(DetectedLanguage.En, "i don't know", "잘 모르겠어요");
        Add(DetectedLanguage.En, "really", "정말요?");
        Add(DetectedLanguage.En, "seriously", "진심이에요?");
        Add(DetectedLanguage.En, "that's crazy", "정말 대박이네요");
        Add(DetectedLanguage.En, "that's awesome", "정말 멋지네요");
        Add(DetectedLanguage.En, "sounds good", "좋아요");
        Add(DetectedLanguage.En, "nice to meet you", "만나서 반가워요");
        Add(DetectedLanguage.En, "good night", "잘 자요");
        Add(DetectedLanguage.En, "see you later", "나중에 봐요");
        Add(DetectedLanguage.En, "see you soon", "곧 봐요");
        Add(DetectedLanguage.En, "what is this", "이게 뭐예요?");
        Add(DetectedLanguage.En, "what happened", "무슨 일이에요?");
        Add(DetectedLanguage.En, "be careful", "조심하세요");
        Add(DetectedLanguage.En, "good job", "잘했어요");
        Add(DetectedLanguage.En, "nice", "좋네요");

        // Chinese (~23 unambiguous high-frequency spoken video phrases)
        Add(DetectedLanguage.Zh, "谢谢", "고마워요");
        Add(DetectedLanguage.Zh, "谢谢你", "감사합니다");
        Add(DetectedLanguage.Zh, "非常感谢", "정말 감사합니다");
        Add(DetectedLanguage.Zh, "不客气", "천만에요");
        Add(DetectedLanguage.Zh, "对不起", "죄송합니다");
        Add(DetectedLanguage.Zh, "不好意思", "실례합니다");
        Add(DetectedLanguage.Zh, "没关系", "괜찮아요");
        Add(DetectedLanguage.Zh, "真的吗", "정말인가요?");
        Add(DetectedLanguage.Zh, "太好了", "정말 잘됐네요");
        Add(DetectedLanguage.Zh, "等一下", "잠깐만요");
        Add(DetectedLanguage.Zh, "太厉害了", "정말 대단해요");
        Add(DetectedLanguage.Zh, "早上好", "좋은 아침이에요");
        Add(DetectedLanguage.Zh, "晚安", "잘 자요");
        Add(DetectedLanguage.Zh, "再见", "안녕히 가세요");
        Add(DetectedLanguage.Zh, "拜拜", "바이바이");
        Add(DetectedLanguage.Zh, "加油", "파이팅");
        Add(DetectedLanguage.Zh, "知道了", "알겠습니다");
        Add(DetectedLanguage.Zh, "明白", "알겠어요");
        Add(DetectedLanguage.Zh, "好的", "좋아요");
        Add(DetectedLanguage.Zh, "没问题", "문제없어요");
        Add(DetectedLanguage.Zh, "好吃", "맛있어요");
        Add(DetectedLanguage.Zh, "可爱", "귀여워요");
        Add(DetectedLanguage.Zh, "为什么", "왜요?");

        return map.ToFrozenDictionary();
    }
}
