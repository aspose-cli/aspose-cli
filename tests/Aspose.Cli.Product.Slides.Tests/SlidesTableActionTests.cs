using System.Text.Json.Nodes;
using Aspose.Cli.Sdk.Tables;
using Aspose.Cli.TestKit;
using Aspose.Slides;
using Xunit;

namespace Aspose.Cli.Product.Slides.Tests;

/// <summary>
/// Each action of the Slides table that no other test runs makes its one engine call: run on a
/// deck of three slides titled "Slide 1" to "Slide 3", the saved file holds what the engine's call
/// leaves, read back with the engine itself.
/// </summary>
public sealed class SlidesTableActionTests
{
    public static TheoryData<string> Actions() => ["copy_slide", "set_slide_size", "replace_text"];

    [Theory]
    [MemberData(nameof(Actions))]
    public void Action_LeavesWhatItsEngineCallLeaves(string action)
    {
        if (action == "replace_text")
        {
            TestLicense.Require("Evaluation mode cuts text longer than five characters short.");
        }

        using var fixture = new SlidesEngineFixture();
        string input = fixture.CreatePresentation();
        uint first;
        using (var deck = new Presentation(input))
        {
            first = deck.Slides[0].SlideId;
        }

        (string op, Func<Presentation, bool> holds) = action switch
        {
            // The copy is compared with its source as the engine reads both: evaluation mode cuts
            // their text short and adds text boxes of its own, a different number to each, so the
            // names are compared as sets. The slides the fixture adds hold other shapes.
            "copy_slide" => Case($$$"""{"do":"copy_slide","args":{"sourceSlide":{{{first}}},"index":3}}""",
                static p => p.Slides.Count == 4
                    && p.Slides[3].Shapes.Select(static shape => shape.Name).ToHashSet().SetEquals(p.Slides[0].Shapes.Select(static shape => shape.Name))
                    && Text(p.Slides[3], "Title 1") == Text(p.Slides[0], "Title 1")),
            "set_slide_size" => Case("""{"do":"set_slide_size","args":{"width":500,"height":400,"scaleType":"DoNotScale"}}""",
                static p => p.SlideSize.Size.Width == 500 && p.SlideSize.Size.Height == 400),
            _ => Case("""{"do":"replace_text","args":{"oldText":"Slide 2","newText":"Second"}}""",
                static p => Text(p.Slides[1], "Title 2") == "Second" && Text(p.Slides[0], "Title 1") == "Slide 1"),
        };
        string output = fixture.File("out.pptx");

        SlidesEditResult result = SlidesEdit.Run(fixture.Session, new TableEditRequest
        {
            Input = input,
            Batch = TestBatch.Parse([JsonNode.Parse(op)]),
            Output = new EditOutput(output),
        });

        Assert.Equal(action, result.Ops[^1].Do);
        using var saved = new Presentation(output);
        Assert.True(holds(saved), $"{action} did not leave what its engine call leaves");

        static (string, Func<Presentation, bool>) Case(string op, Func<Presentation, bool> holds) => (op, holds);
    }

    /// <summary>
    /// The text of the shape the fixture names, Title N on slide N; a slide the fixture adds also
    /// holds its layout's placeholders, one of them named Title 1.
    /// </summary>
    private static string Text(ISlide slide, string name) =>
        slide.Shapes.OfType<IAutoShape>().First(shape => shape.Name == name).TextFrame.Text;
}
