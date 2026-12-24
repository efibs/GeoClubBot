using FluentAssertions;
using UseCases.OutputPorts.AI;
using UseCases.UseCases.AI.ClueOfTheDay;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>The clue as a post: shaped like an answer so the same code renders and uploads it, the guide cited beneath.</summary>
public sealed class ClueOfTheDayPostTests
{
    [Fact]
    public void Build_HeadsWithTheGuide_QuotesItsWords_AndCitesThePictureAsOne()
    {
        var clue = Clue("In Lạng Sơn the poles carry a white band at eye height, seen nowhere else in the north.",
            imageUrl: "https://bot.example/api/v1/ai/images/abc.jpg");

        var post = ClueOfTheDayPost.Build(clue, "🧭 **Clue of the day** — from *{{guide}}*", 900);

        post.Text.Should().Be(
            "🧭 **Clue of the day** — from *Vietnam region guide*\n\n"
            + "In Lạng Sơn the poles carry a white band at eye height, seen nowhere else in the north. [1]");
        post.Images.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Marker = 1,
            ImageUrl = "https://bot.example/api/v1/ai/images/abc.jpg",
            SourceUrl = "https://docs.google.com/document/d/x#heading=h.1",
            Title = "Vietnam region guide > Poles",
            Caption = "In Lạng Sơn the poles carry a white band at eye height, seen nowhere else in the north."
        });
        post.Sources.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Marker = (int?)1,
            Label = "Vietnam region guide > Poles",
            Url = "https://docs.google.com/document/d/x#heading=h.1",
            IsImage = true
        });
        post.ModelUsed.Should().BeEmpty("no model wrote this, so no 'via' line");
    }

    [Fact]
    public void Build_PostsAClueWithoutItsPicture_AsTextCitingTheGuide()
    {
        var post = ClueOfTheDayPost.Build(Clue("Words only, long enough to be a clue of their own here.", imageUrl: null), "Clue", 900);

        post.Images.Should().BeEmpty();
        post.Sources.Should().ContainSingle().Which.IsImage.Should().BeFalse();
    }

    [Fact]
    public void Build_CutsALongClue_AtASentence()
    {
        var text = string.Join(' ', Enumerable.Repeat("A sentence about a pole.", 80));

        var post = ClueOfTheDayPost.Build(Clue(text, "https://img/x.jpg"), "Clue", 200);

        post.Text.Length.Should().BeLessThan(240);
        post.Text.Should().EndWith("pole. [1]");
    }

    [Fact]
    public void Build_NamesAnUntitledGuide_Plainly()
    {
        var clue = Clue("A clue long enough to count as one, about a bollard.", "https://img/x.jpg") with { Title = null, SectionPath = null };

        var post = ClueOfTheDayPost.Build(clue, "From *{{guide}}*", 900);

        post.Text.Should().StartWith("From *a community guide*");
        post.Images[0].Title.Should().Be("a community guide");
    }

    [Fact]
    public void Build_AttachesTheOtherPictures_UnderTheSameNumber_UpToTheLimit()
    {
        var clue = Clue("The river is very blue.", "https://img/photo.jpg") with { ExtraImageUrls = ["https://img/map.png", "https://img/third.png"] };

        var post = ClueOfTheDayPost.Build(clue, "Clue", 900, maxPictures: 2);

        post.Images.Select(image => (image.Marker, image.ImageUrl, image.Position, image.Count)).Should().Equal(
            (1, "https://img/photo.jpg", 1, 2),
            (1, "https://img/map.png", 2, 2));
        post.Sources.Should().ContainSingle();
    }

    [Fact]
    public void Join_TakesOnlyPicturesOfTheSamePlaceAndWords_InTheGuidesOrder()
    {
        var clue = Clue("The river is  very blue.", "https://img/photo.jpg");
        KnowledgeHit Other(string image, string key) =>
            clue with { Id = Guid.NewGuid(), ImageUrl = image, LocalKey = key, Text = "The river is very blue." };
        var tenth = Other("https://img/10.png", "p10-img");
        var fourth = Other("https://img/4.png", "p4-img");

        var joined = ClueCompanions.Join(clue,
        [
            tenth, clue, fourth,
            Other("https://img/words.png", "p5-img") with { Text = "Another tip." },
            Other("https://img/section.png", "p6-img") with { SectionPath = "Vietnam region guide > Signs" },
            Other("https://img/link.png", "p7-img") with { SourceUrl = "https://docs.google.com/document/d/x#heading=h.2" },
            Other("https://img/text.png", "p8") with { Kind = KnowledgeChunkKind.Text, ImageUrl = null }
        ]);

        joined.ImageUrl.Should().Be("https://img/photo.jpg");
        joined.ExtraImageUrls.Should().Equal("https://img/4.png", "https://img/10.png");
        joined.ChunkIds.Should().Equal(clue.Id, fourth.Id, tenth.Id);
    }

    private static KnowledgeHit Clue(string text, string? imageUrl) =>
        new(Guid.NewGuid(), 0f, imageUrl is null ? KnowledgeChunkKind.Text : KnowledgeChunkKind.Image, text,
            "https://docs.google.com/document/d/x#heading=h.1", imageUrl, "Vietnam region guide", "vietnam",
            "Vietnam region guide > Poles", "Author", 0, "gdoc", "x", "p3-img");
}
