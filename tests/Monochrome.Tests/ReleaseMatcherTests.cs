namespace Lidarr.Plugin.Monochrome;

public class ReleaseMatcherTests
{
    private static Detail Single => CatalogExamples.Single;
    private static Status Match(Detail wanted,params Detail[] candidates) =>
        new MonochromeReleaseMatcher().Match(wanted,candidates).Status;

    [Test] public void GuestsAndWhitespace() =>
        Assert.That(Match(Single,Single with {Artists=["fred   V","Lottie Jones"]}),Is.EqualTo(Status.Exact));
    [Test] public void DifferentArtist() =>
        Assert.That(Match(Single,Single with {Artists=["Fred V & Grafix"]}),Is.EqualTo(Status.Conflict));
    [TestCase("Deluxe")][TestCase("Live")][TestCase("Remaster")]
    public void EditionConflict(string edition) =>
        Assert.That(Match(Single,Single with {Edition=edition}),Is.EqualTo(Status.Conflict));
    [Test] public void ExplicitConflict() =>
        Assert.That(Match(Single,Single with {Explicit=true}),Is.EqualTo(Status.Conflict));
    [Test] public void TwoEditions() =>
        Assert.That(Match(Single,Single,Single with {Id="r2"}),Is.EqualTo(Status.Ambiguous));
    [Test] public void IncompleteTracks() =>
        Assert.That(Match(Single,Single with {Tracks=[]}),Is.EqualTo(Status.Possible));
    [Test] public void DiscOrder()
    {
        var a=new Song(1,1,"GBCJY2601082");
        var b=new Song(2,1,"GBCJY2601083");
        var album=Single with {DiscCount=2,TrackCount=2,Tracks=[a,b]};
        Assert.That(Match(album,album with {Tracks=[a]}),Is.Not.EqualTo(Status.Exact));
        Assert.That(Match(album,album with {Tracks=[a with {Isrc=b.Isrc},b with {Isrc=a.Isrc}]}),Is.EqualTo(Status.Conflict));
    }
    [Test] public void OnlyValidGtinIsEvidence()
    {
        var album=Single with {Tracks=[new(1,1,null)]};
        Assert.That(Match(album,album with {Gtin="05061002408183"}),Is.EqualTo(Status.Exact));
        Assert.That(Match(album,album with {Gtin="5061002408184"}),Is.EqualTo(Status.Possible));
        Assert.That(Match(album,album with {Gtin=null}),Is.EqualTo(Status.Possible));
    }
    [Test] public void RecordingMatchWithoutBarcode() =>
        Assert.That(Match(Single,Single with {Gtin=null}),Is.EqualTo(Status.Exact));
    [Test] public void GroupDoesNotOverrideRelease()
    {
        var a=Single with {ReleaseMbid=Guid.NewGuid(),GroupMbid=Guid.NewGuid()};
        Assert.That(Match(a,a with {ReleaseMbid=Guid.NewGuid()}),Is.EqualTo(Status.Conflict));
    }
}
