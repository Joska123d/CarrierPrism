namespace CarrierPrism;

// One cursor for local examples or imports, a second cursor for the archive.
// Page changes discard a comparison, never carry a SIM selection across sources.
internal sealed class ProfileCursor
{
    internal int Index;
    internal bool Differences,NeedsChoice,Bundled,PickingVersion;
    internal string Query="";
    internal ProfileRow? Baseline,Selection;
    internal string? ComparingBuild;
    internal ArchivedPage[]? Editions {get;}
    Sample? cached;
    int cachedIndex=-1;
    internal ProfileCursor(){}
    internal ProfileCursor(ArchivedPage page)
    {
        Editions=Library.Archive.For(page.Product);
        Index=Array.FindIndex(Editions,p=>ReferenceEquals(p,page));
        if(Index<0)throw new InvalidDataException("Stale edition");
    }
    internal void ResetComparison()
    {
        Baseline=null;ComparingBuild=null;Differences=false;PickingVersion=false;
    }
    internal Sample Current(Sample[] examples)
    {
        if(Editions==null)return examples[Index];
        if(cached==null||Index!=cachedIndex)
        {
            cached=Library.Archive.Open(Editions[Index]);
            cachedIndex=Index;
        }
        return cached;
    }
}
