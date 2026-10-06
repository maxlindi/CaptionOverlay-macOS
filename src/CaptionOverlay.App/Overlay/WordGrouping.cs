namespace CaptionOverlay.App.Overlay;

/// <summary>
/// Decides which words are read as one unit in word-by-word mode: function words lean on the word that follows
/// ("the house", "der Hund"), a few particles on the word before ("give up"), and common phrases stay together
/// ("a lot of", "zum Beispiel"). Never across punctuation. English and German.
/// </summary>
internal static class WordGrouping
{
    /// <summary>Characters per word that a group may take up (3 words = 18 characters).</summary>
    private const int CharsPerWord = 6;

    private static readonly HashSet<string> BindsForward = new(StringComparer.OrdinalIgnoreCase)
    {
        // English: articles, prepositions, pronouns, auxiliaries, short conjunctions
        "a", "an", "the", "of", "to", "in", "on", "at", "for", "with", "by", "from", "into", "onto", "about", "over", "under",
        "and", "or", "but", "if", "as", "so", "than", "that", "this", "these", "those", "not", "no",
        "i", "you", "he", "she", "it", "we", "they", "me", "him", "her", "us", "them",
        "my", "your", "his", "its", "our", "their",
        "is", "are", "was", "were", "be", "am", "do", "does", "did", "have", "has", "had", "will", "would", "can", "could", "should", "must", "may", "might",
        // German
        "der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "eines",
        "und", "oder", "aber", "denn", "wenn", "als", "wie", "dass", "weil", "zu", "zum", "zur", "im", "am", "um", "an", "auf", "aus", "bei", "mit", "nach", "von", "vom", "für", "über", "unter", "vor", "durch", "ohne",
        "ich", "du", "er", "sie", "es", "wir", "ihr", "mich", "dich", "ihn", "uns", "euch", "mein", "dein", "sein", "unser", "euer",
        "nicht", "kein", "keine", "ist", "sind", "war", "waren", "bin", "bist", "hat", "habe", "haben", "wird", "werden", "kann", "muss", "soll", "will",
    };

    private static readonly HashSet<string> BindsBackward = new(StringComparer.OrdinalIgnoreCase)
    {
        "up", "out", "off", "down", "away", "back", "along", "not", "too", "it", "them", "me", "you", "him", "her", "us", "to",
        "nicht", "mehr", "auch", "schon", "noch", "doch", "mal", "es", "mir", "dir", "uns", "zu",
    };

    // Fixed pairs; a third word follows through the forward/backward rules ("a lot" + "of", "in order" + "to").
    private static readonly HashSet<string> Phrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "lot of", "kind of", "sort of", "out of", "because of", "instead of", "full of", "full of", "part of", "one of", "some of",
        "going to", "want to", "have to", "has to", "need to", "used to", "able to", "trying to", "got to", "supposed to",
        "in order", "order to", "as well", "of course", "you know", "i mean", "thank you", "right now", "at least", "so far",
        "even though", "a bit", "no one", "every day", "last year", "next to", "such as", "as if", "more than", "less than",
        "jeden fall", "auf jeden", "ein bisschen", "zum beispiel", "noch nicht", "gar nicht", "nicht mehr", "es gibt", "zum glück",
        "vielleicht nicht", "ein paar", "zu tun", "um zu", "so dass", "sehr gut", "heute morgen", "im moment", "vor allem", "nach hause",
    };

    /// <summary>True if <paramref name="next"/> should be shown together with the chunk so far (a chunk has at most <paramref name="maxWords"/> words).</summary>
    public static bool ShouldBind(string chunk, string next, int maxWords)
    {
        if (chunk.Split(' ').Length >= maxWords || chunk.Length + 1 + next.Length > maxWords * CharsPerWord)
        {
            return false;
        }
        string last = chunk[(chunk.LastIndexOf(' ') + 1)..];
        if (EndsSentencePart(last))
        {
            return false;
        }
        string a = Core(last);
        string b = Core(next);
        if (a.Length == 0 || b.Length == 0)
        {
            return false;
        }
        return BindsForward.Contains(a) || IsContraction(a) || BindsBackward.Contains(b) && a.Length > 1 || Phrases.Contains($"{a} {b}");
    }

    private static bool EndsSentencePart(string word)
    {
        char c = word[^1];
        return c is '.' or ',' or ';' or ':' or '!' or '?' or '…' or '–' or '—';
    }

    private static bool IsContraction(string word) => word.Length <= 6 && (word.Contains('\'') || word.Contains('’'));

    private static string Core(string word) => word.Trim('.', ',', ';', ':', '!', '?', '…', '"', '“', '”', '„', '«', '»', '(', ')', '[', ']', '–', '—').ToLowerInvariant();
}
