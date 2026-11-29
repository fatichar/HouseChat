using HouseChat.Domain;

namespace HouseChat.Domain.Tests;

/// <summary>Flat numbers are never public: not in the slug, the name, or the display label.</summary>
public class FlatPrivacyTests
{
    private static Place Project()
    {
        var p = Place.NewProject("Riverstone Heights", new Locality { Id = 1, Name = "Kharadi", City = "Pune", Slug = "kharadi" });
        p.Id = 42;
        return p;
    }

    [Theory]
    [InlineData("C", "1203", "3 BHK")]
    [InlineData("Tower B", "B-704", "2 BHK")]
    [InlineData(null, "A1502", null)]
    [InlineData("D", "0102", "1 RK")]
    public void Flat_number_never_appears_in_public_fields(string? tower, string unit, string? config)
    {
        var digits = new string(unit.Where(char.IsDigit).ToArray());
        for (var i = 0; i < 50; i++) // the slug suffix is random; try many
        {
            var flat = Place.NewUnit(Project(), tower, unit, config: config);
            Assert.DoesNotContain(digits, flat.PublicSlug, StringComparison.Ordinal);
            Assert.DoesNotContain(digits, flat.Name, StringComparison.Ordinal);
            Assert.DoesNotContain(digits, flat.DisplayName, StringComparison.Ordinal);
            Assert.Equal(unit, flat.UnitNoPrivate);
        }
    }

    [Fact]
    public void Display_name_uses_tower_floor_and_config()
    {
        var flat = Place.NewUnit(Project(), "Wing C", "C-1203", config: "3 BHK");
        Assert.Equal("Tower C · floor 12 · 3 BHK", flat.DisplayName);
        Assert.Equal(12, flat.Floor);
        Assert.StartsWith("riverstone-heights-kharadi-c-f12-3-bhk-", flat.PublicSlug, StringComparison.Ordinal);
        Assert.Equal(["main"], flat.Threads.Select(t => t.Key));
    }

    [Theory]
    [InlineData("1203", 12)]
    [InlineData("504", 5)]
    [InlineData("0102", 1)]
    [InlineData("12", null)]
    [InlineData("a12", null)]
    public void Floor_is_guessed_from_flat_number(string normalized, int? floor) =>
        Assert.Equal(floor, Place.GuessFloor(normalized));

    [Fact]
    public void Flat_requires_saved_project()
    {
        var unsaved = Place.NewProject("X Towers", new Locality { Id = 1, Name = "K", City = "Pune", Slug = "k" });
        Assert.Throws<ArgumentException>(() => Place.NewUnit(unsaved, "A", "101"));
    }
}
