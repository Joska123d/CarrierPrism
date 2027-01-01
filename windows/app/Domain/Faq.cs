using System.IO;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// One offline catalog for both interface languages. Search uses the same keys
// in both languages and has no access to the device or user data.
internal sealed record FaqArticle(string Id,string Keywords,string QuestionRu,string AnswerRu,string QuestionEn,string AnswerEn)
{
    internal string Question(bool english)=>english?QuestionEn:QuestionRu;
    internal string Answer(bool english)=>english?AnswerEn:AnswerRu;
}
internal static class Faq
{
    sealed record Row(FaqArticle Article,string Title,string Terms,string Full);
    static readonly Row[] Index=Load();
    internal static int Count=>Index.Length;

    static Row[] Load()
    {
        using var stream=typeof(Faq).Assembly.GetManifestResourceStream("CarrierSelector.Faq.json")
            ??throw new InvalidDataException("FAQ");
        var articles=JsonSerializer.Deserialize<FaqArticle[]>(stream)??[];
        return articles.Select(a=>{
            string title=Normal(a.QuestionRu+" "+a.QuestionEn);
            string terms=Normal(a.Keywords);
            string full=title+" "+terms+" "+Normal(a.AnswerRu+" "+a.AnswerEn);
            return new Row(a,title,terms,full);
        }).ToArray();
    }

    // Treat typographic dashes and unusual spacing as separators. A query
    // made up of punctuation only is different from clearing the field.
    static string Normal(string text)
    {
        var result=new StringBuilder(text.Length);
        bool gap=false;
        foreach(char ch in text)
        {
            if(!char.IsLetterOrDigit(ch)){gap=true;continue;}
            if(gap&&result.Length>0)result.Append(' ');
            result.Append(ch is 'ё' or 'Ё'?'е':char.ToLowerInvariant(ch));
            gap=false;
        }
        return (" "+result+" ").Replace("wi fi ","wifi ").Replace("вай фай ","вайфай ")
            .Replace(" е sim "," esim ").Replace(" e sim "," esim ").Replace(" 5 g "," 5g ").Trim();
    }

    static int Rank(Row r,string phrase,string[] words)
    {
        if(r.Title.Contains(phrase,StringComparison.Ordinal))return 0;
        if(r.Terms.Contains(phrase,StringComparison.Ordinal))return 1;
        if(words.All(w=>r.Title.Contains(w,StringComparison.Ordinal)||r.Terms.Contains(w,StringComparison.Ordinal)))return 2;
        return words.All(w=>r.Full.Contains(w,StringComparison.Ordinal))?3:4;
    }

    internal static (FaqArticle[] Items,bool Layout) Find(string query)
    {
        if(string.IsNullOrWhiteSpace(query))return (Index.Select(r=>r.Article).ToArray(),false);
        var phrase=Normal(query);
        if(phrase.Length==0)return ([],false);
        var words=phrase.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        bool changed=false;
        // Correct one word at a time, keeping a valid term from either alphabet.
        // Never feed user input to a network service or rewrite their query.
        for(int i=0;i<words.Length;i++)
        {
            string word=words[i];
            if(word.Length<2||Index.Any(r=>r.Full.Contains(word,StringComparison.Ordinal)))continue;
            string other=Normal(ProfileGlossary.OtherLayout(word));
            if(other.Length<2||!Index.Any(r=>r.Title.Contains(other,StringComparison.Ordinal)||
                                           r.Terms.Contains(other,StringComparison.Ordinal)))continue;
            changed=true;words[i]=other;
        }
        if(changed)phrase=string.Join(' ',words);
        var items=Index.Select(r=>(r.Article,Order:Rank(r,phrase,words)))
            .Where(s=>s.Order<4).OrderBy(s=>s.Order).Select(s=>s.Article).ToArray();
        return (items,changed&&items.Length>0);
    }
}
