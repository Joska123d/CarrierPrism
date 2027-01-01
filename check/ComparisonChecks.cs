using System.Text.Json;
using CarrierPrism;
using CarrierPrism.Transfer;

// Generated on public 8.14.1 Windows sources. Only names and column numbers
// are retained, never server addresses or a user's own profile data.
internal static class ComparisonChecks
{
    sealed record Example(string Product,string Build,string A,string B,int[] Fields);
    internal static void Run(string source)
    {
        var proof=JsonSerializer.Deserialize<Example[]>(File.ReadAllBytes(Path.Combine(source,"WindowsPairs.json")))!;
        var archive=Library.Archive;
        int pages=0,checks=0,centers=0;
        foreach(var group in proof.GroupBy(x=>(x.Product,x.Build)))
        {
            var page=archive.For(group.Key.Product).Single(x=>x.Build==group.Key.Build);
            ++pages;
            foreach(var pair in group)
            {
                var a=archive.Find(page,pair.A)??throw new InvalidDataException(pair.A);
                var b=archive.Find(page,pair.B)??throw new InvalidDataException(pair.B);
                var result=Library.Compare(a,b,true);
                if(!pair.Fields.SequenceEqual(result)||!result.SequenceEqual(Library.Compare(b,a,true)))
                    throw new InvalidDataException($"{pair.Product}/{pair.Build} {pair.A} {pair.B} expected {string.Join(',',pair.Fields)} actual {string.Join(',',result)}");
                if(Library.DifferentCenter(a.Notes![26],b.Notes![26]))++centers;
                ++checks;
            }
        }
        if(pages!=archive.All.Count(p=>p.Count>1)||centers==0)throw new InvalidDataException("Pair coverage");
        var data=ReferenceReview.Parse(File.ReadAllBytes(Path.Combine(source,"Full.cprx")));
        var imported=ReferenceReview.Samples(data);
        int matched=0;
        foreach(var sample in imported)
        {
            var original=Library.Book.Snapshots.Single(s=>s.Target==sample.Target);
            if(sample.Files.Length!=original.Files.Length)throw new InvalidDataException("Sample length");
            foreach(var (a,b) in sample.Files.Zip(original.Files))
            {
                if(a.Notes==null||b.Notes==null||a.Name!=b.Name||a.Version!=b.Version||
                    !a.Notes.SequenceEqual(b.Notes)||Library.Compare(a,b,true).Length!=0)
                    throw new InvalidDataException("Transfer comparison mismatch");
                ++matched;
            }
        }
        if(matched!=data.Count)throw new InvalidDataException("Import count");
        var pairDoc=ReferenceReview.Parse(File.ReadAllBytes(Path.Combine(source,"Pair.cprx")));
        var originalPair=ReferenceReview.Samples(pairDoc).Single().Files;
        var split=Library.Compare(originalPair[0],originalPair[1],true);
        var target=pairDoc.Document.Data.Snapshots.Single().Target;
        var control=proof.Single(p=>p.Product==target.Product&&p.Build==target.Build&&p.A=="Tele2_ru"&&p.B=="MobiCom_mn");
        if(!split.SequenceEqual(control.Fields))throw new InvalidDataException("Different after transfer");
        Console.WriteLine($"OK {checks} Windows comparisons, {pages} pages, {centers} MMS center pairs, {matched} transferred rows, {split.Length} t2/MobiCom changes");
    }
}