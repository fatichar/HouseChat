using HouseChat.Domain;
using HouseChat.Domain.Identity;

namespace HouseChat.Domain.Tests;

public class CanonicalKeyTests
{
    private static readonly Locality Kharadi = new() { Id = 1, Name = "Kharadi", City = "Pune", Slug = "kharadi" };

    [Theory]
    [InlineData("Riverstone Heights", "riverstone heights")]
    [InlineData("Riverstone Heights", "The Riverstone Heights CHS")]
    [InlineData("Riverstone Heights", "Riverstone-Heights Apartments")]
    [InlineData("Gera's Planet of Joy", "Geras Planet Of Joy")]
    [InlineData("Sun & Sand", "Sun and Sand")]
    [InlineData("Café Towers", "Cafe Towers")]
    public void Same_project_spelled_differently_gets_same_key(string a, string b) =>
        Assert.Equal(
            CanonicalKeys.Project(a, "Pune", "kharadi", null),
            CanonicalKeys.Project(b, "Pune", "kharadi", null));

    [Fact]
    public void Different_phases_stay_different() =>
        Assert.NotEqual(
            CanonicalKeys.Project("Riverstone Phase I", "Pune", "kharadi", null),
            CanonicalKeys.Project("Riverstone Phase II", "Pune", "kharadi", null));

    [Fact]
    public void Same_name_in_another_locality_is_a_different_project() =>
        Assert.NotEqual(
            CanonicalKeys.Project("Green Park", "Pune", "kharadi", null),
            CanonicalKeys.Project("Green Park", "Pune", "wakad", null));

    [Theory]
    [InlineData("P52100031802")]
    [InlineData("p52100031802")]
    [InlineData(" P-521-000-31802 ")]
    public void Rera_number_wins_over_name(string rera)
    {
        Assert.Equal("rera:P52100031802", CanonicalKeys.Project("Anything", "Pune", "kharadi", rera));
        Assert.Equal("rera:P52100031802", CanonicalKeys.Project("Totally different name", "Pune", "wagholi", rera));
    }

    [Theory]
    [InlineData("C", "1203")]
    [InlineData("Tower C", "1203")]
    [InlineData("Wing-C", "C-1203")]
    [InlineData("c wing", "Flat C1203")]
    [InlineData("Bldg C", "#1203")]
    [InlineData("C", "Flat No. 1203")]
    public void Same_flat_spelled_differently_gets_same_key(string tower, string unit) =>
        Assert.Equal("unit:42:c:1203", CanonicalKeys.Unit(42, tower, unit));

    [Fact]
    public void Same_number_in_another_tower_is_a_different_flat() =>
        Assert.NotEqual(CanonicalKeys.Unit(42, "A", "1203"), CanonicalKeys.Unit(42, "B", "1203"));

    [Fact]
    public void Flat_without_tower_keeps_letter_prefix() =>
        Assert.Equal("unit:42::a1203", CanonicalKeys.Unit(42, null, "A-1203"));

    [Fact]
    public void Empty_identity_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => CanonicalKeys.Project("The CHS", "Pune", "kharadi", null));
        Assert.Throws<ArgumentException>(() => CanonicalKeys.Unit(1, "A", "Flat"));
    }

    [Theory]
    [InlineData("Kolte-Patil Developers Pvt. Ltd.", "Kolte Patil")]
    [InlineData("Example Realty Pvt. Ltd.", "example realty")]
    [InlineData("Godrej Properties Limited", "GODREJ")]
    [InlineData("Shapoorji Pallonji & Co.", "Shapoorji Pallonji and Company")]
    public void Builder_spellings_share_one_key(string a, string b) =>
        Assert.Equal(CanonicalKeys.Builder(a), CanonicalKeys.Builder(b));

    [Fact]
    public void Different_builders_get_different_keys() =>
        Assert.NotEqual(CanonicalKeys.Builder("Sample Developers"), CanonicalKeys.Builder("Example Realty"));

    [Fact]
    public void Builder_made_only_of_filler_words_keeps_its_name()
    {
        Assert.Equal("builder:realtygroup", CanonicalKeys.Builder("Realty Group"));
        Assert.Throws<ArgumentException>(() => CanonicalKeys.Builder(" - "));
    }

    [Theory]
    [InlineData("Riverstone Heights", "kharadi", "riverstone-heights-kharadi")]
    [InlineData("Ganga Altus Kharadi", "kharadi", "ganga-altus-kharadi")]
    [InlineData("Palladio Kharadi Central Phase 2", "kharadi", "palladio-kharadi-central-phase-2")]
    [InlineData("Kharadiwala Towers", "kharadi", "kharadiwala-towers-kharadi")]
    public void Project_slug_adds_the_locality_only_when_the_name_lacks_it(string name, string locality, string slug) =>
        Assert.Equal(slug, Place.ProjectSlug(name, locality));

    [Fact]
    public void Project_factory_sets_key_slug_and_fixed_threads()
    {
        var p = Place.NewProject("Riverstone Heights", Kharadi, reraId: "p52100000001", source: PlaceSource.Rera);
        Assert.Equal("rera:P52100000001", p.CanonicalKey);
        Assert.Equal("riverstone-heights-kharadi", p.PublicSlug);
        Assert.True(p.Verified);
        Assert.Equal(["owners", "house-hunters", "progress", "deals", "issues", "reviews", "residents"], p.Threads.Select(t => t.Key));
    }
}
