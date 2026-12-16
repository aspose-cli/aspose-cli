using System.CommandLine;
using System.Globalization;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.Extensibility.Commanding;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.Sdk.Tests;
using Aspose.Cli.Sdk.Text;
using Xunit;

namespace Aspose.Cli.Platform.Tests.Sdk;

public sealed class SearchOptionsTests
{
    [Fact]
    public void Read_ReturnsTheValidatedQuery()
    {
        SearchQuery query = Read(new SearchOptions(), "--pattern", "Total", "--case-sensitive");

        Assert.Equal("Total", query.Text.Pattern);
        Assert.True(query.Text.CaseSensitive);
        Assert.Null(query.Text.Expression);
        Assert.Equal(SearchOptions.DefaultMaxHits, query.MaxHits);
    }

    [Fact]
    public void Parse_TakesNoScopeAndRequiresThePattern()
    {
        Assert.NotEmpty(Parse(new SearchOptions(), "--pattern", "x", "--scope", "body").Errors);
        Assert.NotEmpty(Parse(new SearchOptions()).Errors);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10001")]
    public void Read_BoundsTheHitBudgetInOnePlace(string maxHits)
    {
        CliException error = Assert.Throws<CliException>(
            () => Read(new SearchOptions(), "--pattern", "x", "--max-hits", maxHits));

        Assert.Equal(ErrorCodes.OptionInvalid, error.Code);
        Assert.Equal(SearchOptions.MaximumHits, Read(
            new SearchOptions(), "--pattern", "x", "--max-hits", "10000").MaxHits);
    }

    [Fact]
    public void Window_SkipsEarlierMatchesAndResumesAfterTheReturnedHits()
    {
        SearchQuery query = Read(new SearchOptions(), "--pattern", "a b", "--regex", "--max-hits", "2", "--skip", "1");
        SearchHits<int> hits = query.Collect<int>();

        int offered = 0;
        foreach (int match in Enumerable.Range(1, 5))
        {
            offered++;
            if (!hits.Offer(() => match))
            {
                break;
            }
        }

        Assert.Equal([2, 3], hits.Hits);
        Assert.Equal(4, offered);
        Assert.Equal(new Dictionary<string, string> { ["skip"] = "3" }, hits.Window().Next);
        Assert.Null(query.Collect<int>().Window().Next);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("(", true)]
    [InlineData("a*", true)]
    [InlineData("^", true)]
    public void Read_RejectsAnEmptyPatternAnInvalidRegexAndAnEmptyMatch(string pattern, bool regex)
    {
        string[] arguments = regex ? ["--pattern", pattern, "--regex"] : ["--pattern", pattern];

        CliException error = Assert.Throws<CliException>(() => Read(new SearchOptions(), arguments));

        Assert.Equal(ErrorCodes.OptionInvalid, error.Code);
        Assert.Contains("--pattern", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TextSearch_CountsOnlyNonEmptyMatches()
    {
        TextSearch boundary = TextSearch.Create(@"\b", regex: true, caseSensitive: false);
        TextSearch literal = TextSearch.Create("ab", regex: false, caseSensitive: false);

        Assert.False(boundary.IsMatch("word"));
        Assert.Empty(boundary.Find("word"));
        Assert.Equal([(0, 2), (3, 2)], literal.Find("AB-ab"));
        Assert.True(literal.IsMatch("xAbx"));
    }

    [Fact]
    public void TextSearch_MatchesCaseInsensitivelyWithoutTheCurrentCulture()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.True(TextSearch.Create("I", regex: true, caseSensitive: false).IsMatch("i"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void TextSearch_TranslatesARegexTimeout()
    {
        TextSearch catastrophic = TextSearch.Create("(a+)+$", regex: true, caseSensitive: true);

        CliException error = Assert.Throws<CliException>(
            () => catastrophic.IsMatch(new string('a', 5_000) + "!"));

        Assert.Equal(ErrorCodes.OperationTimeout, error.Code);
    }

    [Fact]
    public void TextSearch_ContextShowsFortyCharactersAroundTheMatchOnOneLine()
    {
        string before = new('a', 50);
        string after = new('b', 50);

        Assert.Equal("one two three four", TextSearch.Context("one\r\ntwo\tthree\vfour", 5, 3));
        Assert.Equal("…" + new string('a', 40) + "X" + new string('b', 40) + "…", TextSearch.Context(before + "X" + after, 50, 1));
        Assert.Equal("short", TextSearch.Context("short", 0, 5));
    }

    [Fact]
    public void Read_KeepsEveryProblemToReportThemTogether()
    {
        CliException error = Assert.Throws<CliException>(
            () => Read(new SearchOptions(), "--pattern", "(", "--regex", "--max-hits", "0", "--skip", "-1"));

        Assert.Equal(ErrorCodes.OptionInvalid, error.Code);
        Assert.Equal("--max-hits", error.Details!["option"]!.GetValue<string>());
        Assert.Contains("--skip", error.Message, StringComparison.Ordinal);
        Assert.Contains("--pattern", error.Message, StringComparison.Ordinal);
    }

    // The problems Read keeps are reported once the command line has passed its checks.
    private static SearchQuery Read(SearchOptions options, params string[] arguments)
    {
        ParseResult parse = Parse(options, arguments);
        StandardInvocation standard = new StandardOptions(new CommandTraits()).Bind(
            parse, new PathResolver(Directory.GetCurrentDirectory()), new InputSource(TestBudgets.Create()), static _ => null);
        SearchQuery query = options.Read(parse, standard);
        standard.Checked();
        return query;
    }

    private static ParseResult Parse(SearchOptions options, params string[] arguments)
    {
        var command = new Command("search");
        foreach (Option option in options.Options)
        {
            command.Options.Add(option);
        }
        return command.Parse(arguments);
    }
}
