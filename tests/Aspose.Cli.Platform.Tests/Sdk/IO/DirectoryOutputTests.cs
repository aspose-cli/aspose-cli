using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Output;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

public sealed class DirectoryOutputTests
{
    [Fact]
    public void Write_CreatesTheDirectoryAtTheFirstFile_AndWritesEachFileUnderItsName()
    {
        using var temp = new TempDirectory();
        string target = temp.File(Path.Combine("new", "pages"));
        using (var output = new DirectoryOutput(TestBudgets.Create(), target))
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
            PublishedFile first = output.Write("doc.1.png", path => File.WriteAllText(path, "one"));
            Assert.Equal(new PublishedFile(Path.Combine(target, "doc.1.png"), 3), first);
            Assert.Equal("one", File.ReadAllText(first.Path));
            output.Write("doc.2.png", path => File.WriteAllText(path, "two!"));
            output.Commit();
        }

        Assert.Equal(["doc.1.png", "doc.2.png"], Directory.EnumerateFileSystemEntries(target).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("two!", File.ReadAllText(Path.Combine(target, "doc.2.png")));
    }

    [Fact]
    public void WriteWithCompanions_ListsTheFileThenWhatTheEngineWroteBesideItInOrdinalOrder()
    {
        using var temp = new TempDirectory();
        string target = temp.File("md");
        IReadOnlyList<PublishedFile> files;
        using (var output = new DirectoryOutput(TestBudgets.Create(), target))
        {
            files = output.WriteWithCompanions("doc.md", path =>
            {
                File.WriteAllText(path, "![](image_1.png)");
                string beside = Path.GetDirectoryName(path)!;
                File.WriteAllText(Path.Combine(beside, "image_2.png"), "22");
                File.WriteAllText(Path.Combine(beside, "image_1.png"), "1");
                Directory.CreateDirectory(Path.Combine(beside, "res"));
                File.WriteAllText(Path.Combine(beside, "res", "a.css"), "css");
            });
            output.Commit();
        }

        Assert.Equal(
            [
                new PublishedFile(Path.Combine(target, "doc.md"), 16),
                new PublishedFile(Path.Combine(target, "image_1.png"), 1),
                new PublishedFile(Path.Combine(target, "image_2.png"), 2),
                new PublishedFile(Path.Combine(target, "res", "a.css"), 3),
            ],
            files);
    }

    [Theory]
    [InlineData("file", "Output file already exists: ")]
    [InlineData("empty directory", "Output directory already exists: ")]
    [InlineData("directory with a hidden file", "Output directory already exists: ")]
    public void Constructor_RefusesAnythingAtThePathAndLeavesIt(string occupant, string message)
    {
        using var temp = new TempDirectory();
        string target = temp.File("pages");
        if (occupant == "file")
        {
            File.WriteAllText(target, "a file");
        }
        else
        {
            Directory.CreateDirectory(target);
        }

        if (occupant == "directory with a hidden file")
        {
            string hidden = Path.Combine(target, "desktop.ini");
            File.WriteAllText(hidden, "keep");
            File.SetAttributes(hidden, FileAttributes.Hidden);
        }

        CliException error = Assert.Throws<CliException>(() => new DirectoryOutput(TestBudgets.Create(), target));

        Assert.Equal(ErrorCodes.OutputExists, error.Code);
        Assert.Equal(message + target, error.Message);
        Assert.Equal(target, error.Details!["path"]!.GetValue<string>());
        Assert.Equal(["pages"], Directory.EnumerateFileSystemEntries(temp.Path).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Write_WhenAnotherProcessCreatesTheDirectoryFirst_IsOutputExistsAndKeepsWhatItCreated(bool file)
    {
        using var temp = new TempDirectory();
        string target = temp.File(Path.Combine("new", "pages"));
        var faults = new Faults(point =>
        {
            if (point.Kind != PublicationFaultKind.Publish)
            {
                return;
            }

            if (file)
            {
                File.WriteAllText(target, "theirs");
            }
            else
            {
                Directory.CreateDirectory(target);
                File.WriteAllText(Path.Combine(target, "theirs.txt"), "theirs");
            }
        });
        using (var output = new DirectoryOutput(TestBudgets.Create(), target, faults))
        {
            CliException error = Assert.Throws<CliException>(() => output.Write("doc.1.png", path => File.WriteAllText(path, "ours")));
            Assert.Equal(ErrorCodes.OutputExists, error.Code);
        }

        Assert.Equal("theirs", File.ReadAllText(file ? target : Path.Combine(target, "theirs.txt")));
        Assert.Equal(["pages"], Directory.EnumerateFileSystemEntries(temp.File("new")).Select(Path.GetFileName));
    }

    [Fact]
    public void Write_OfAFileAnotherProcessPutInTheDirectory_IsOutputExists_AndAFailedSetDeletesOnlyItsOwnFiles()
    {
        using var temp = new TempDirectory();
        ResourceBudgetLedger budgets = TestBudgets.Create();
        string target = temp.File("pages");
        using (var output = new DirectoryOutput(budgets, target))
        {
            output.Write("doc.1.png", path => File.WriteAllText(path, "ours"));
            File.WriteAllText(Path.Combine(target, "doc.2.png"), "theirs");
            CliException error = Assert.Throws<CliException>(() => output.Write("doc.2.png", path => File.WriteAllText(path, "ours")));
            Assert.Equal(ErrorCodes.OutputExists, error.Code);
            Assert.Equal(Path.Combine(target, "doc.2.png"), error.Details!["path"]!.GetValue<string>());
        }

        Assert.Equal(["doc.2.png"], Directory.EnumerateFileSystemEntries(target).Select(Path.GetFileName));
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(target, "doc.2.png")));
        Assert.Equal([target], budgets.RetainedStaging);
    }

    [Fact]
    public void WriteWithCompanions_OfAFileAnotherProcessPutInTheDirectory_IsOutputExists_AndKeepsWhatItFinds()
    {
        using var temp = new TempDirectory();
        string target = temp.File("site");
        using (var output = new DirectoryOutput(TestBudgets.Create(), target))
        {
            // An earlier file stands for the moment between the directory's creation and the
            // claim of the engine's file, when another process can put files in it.
            output.Write("first.txt", path => File.WriteAllText(path, "ours"));
            File.WriteAllText(Path.Combine(target, "deck.html"), "theirs");
            File.WriteAllText(Path.Combine(target, "theirs.txt"), "theirs");
            CliException error = Assert.Throws<CliException>(() => output.WriteWithCompanions("deck.html", path => File.WriteAllText(path, "ours")));
            Assert.Equal(ErrorCodes.OutputExists, error.Code);
        }

        Assert.Equal(["deck.html", "theirs.txt"], Directory.EnumerateFileSystemEntries(target).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(target, "deck.html")));
    }

    [Fact]
    public void Dispose_WithoutCommit_DeletesTheFilesTheDirectoryAndTheParentsItCreated()
    {
        using var temp = new TempDirectory();
        ResourceBudgetLedger budgets = TestBudgets.Create();
        using (var output = new DirectoryOutput(budgets, temp.File(Path.Combine("new", "sub", "pages"))))
        {
            output.Write("doc.1.png", path => File.WriteAllText(path, "one"));
            output.Write("doc.2.png", path => File.WriteAllText(path, "two"));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
        Assert.Empty(budgets.RetainedStaging);
    }

    [Fact]
    public void Dispose_AfterAWriteFails_LeavesNothing()
    {
        using var temp = new TempDirectory();
        using (var output = new DirectoryOutput(TestBudgets.Create(), temp.File("pages")))
        {
            output.Write("doc.1.png", path => File.WriteAllText(path, "one"));
            Assert.Throws<InvalidOperationException>(() => output.Write("doc.2.png", path =>
            {
                File.WriteAllText(path, "half");
                throw new InvalidOperationException("The engine failed.");
            }));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void Dispose_AfterTheEngineFailsBesideItsFile_DeletesWhatItWrote()
    {
        using var temp = new TempDirectory();
        using (var output = new DirectoryOutput(TestBudgets.Create(), temp.File("site")))
        {
            Assert.Throws<InvalidOperationException>(() => output.WriteWithCompanions("deck.html", path =>
            {
                string beside = Path.GetDirectoryName(path)!;
                File.WriteAllText(Path.Combine(beside, "animation.js"), "js");
                Directory.CreateDirectory(Path.Combine(beside, "fonts"));
                File.WriteAllText(Path.Combine(beside, "fonts", "a.woff"), "font");
                throw new InvalidOperationException("The engine failed.");
            }));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void Commit_OfNoFiles_CreatesNothing()
    {
        using var temp = new TempDirectory();
        using (var output = new DirectoryOutput(TestBudgets.Create(), temp.File(Path.Combine("x", "deep"))))
        {
            output.Commit();
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void Commit_KeepsTheSetAndDisposeAfterItDeletesNothing()
    {
        using var temp = new TempDirectory();
        string target = temp.File("pages");
        var output = new DirectoryOutput(TestBudgets.Create(), target);
        output.Write("doc.1.png", path => File.WriteAllText(path, "one"));
        output.Commit();
        output.Dispose();

        Assert.Equal("one", File.ReadAllText(Path.Combine(target, "doc.1.png")));
    }

    [Fact]
    public void Commit_WhenCancelled_DeletesTheSet()
    {
        using var temp = new TempDirectory();
        using var cancellation = new CancellationTokenSource();
        using (var output = new DirectoryOutput(new ResourceBudgetLedger(cancellation: cancellation.Token), temp.File("pages")))
        {
            output.Write("doc.1.png", path => File.WriteAllText(path, "one"));
            cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(output.Commit);
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void WriteWithCompanions_OverTheOutputBudget_DeletesTheSet()
    {
        using var temp = new TempDirectory();
        using (var output = new DirectoryOutput(TestBudgets.Create(
            new Dictionary<string, long> { [ResourceBudgetKinds.OutputBytes] = 5 }), temp.File("md")))
        {
            Assert.Throws<CliException>(() => output.WriteWithCompanions("doc.md", path =>
            {
                File.WriteAllText(path, "md");
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(path)!, "image_1.png"), "too large");
            }));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void Dispose_WhenAFileOfTheSetCannotBeDeleted_LeavesItAndRecordsTheDirectory()
    {
        using var temp = new TempDirectory();
        ResourceBudgetLedger budgets = TestBudgets.Create();
        string target = temp.File("pages");
        var output = new DirectoryOutput(budgets, target);
        output.Write("doc.1.png", path => File.WriteAllText(path, "one"));
        output.Write("doc.2.png", path => File.WriteAllText(path, "two"));
        // Another program holds the file open without sharing its deletion.
        using (new FileStream(Path.Combine(target, "doc.1.png"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            output.Dispose();
        }

        Assert.Equal(["doc.1.png"], Directory.EnumerateFileSystemEntries(target).Select(Path.GetFileName));
        Assert.Equal([target], budgets.RetainedStaging);
    }

    [Fact]
    public void Dispose_DeletesAReadOnlyFileOfTheSet()
    {
        using var temp = new TempDirectory();
        using (var output = new DirectoryOutput(TestBudgets.Create(), temp.File("pages")))
        {
            output.Write("doc.1.png", path =>
            {
                File.WriteAllText(path, "one");
                File.SetAttributes(path, FileAttributes.ReadOnly);
            });
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Path));
    }

    [Fact]
    public void WriteWithCompanions_RefusesALinkTheEngineWrote_AndDisposeDeletesTheLinkNotWhatItNames()
    {
        using var temp = new TempDirectory();
        string outside = Directory.CreateDirectory(temp.File("outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        using (var output = new DirectoryOutput(TestBudgets.Create(), temp.File("site")))
        {
            CliException error = Assert.Throws<CliException>(() => output.WriteWithCompanions("deck.html", path =>
            {
                File.WriteAllText(path, "html");
                FileSystemLinks.CreateDirectoryLink(Path.Combine(Path.GetDirectoryName(path)!, "link"), outside);
            }));
            Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        }

        Assert.Equal("keep", File.ReadAllText(Path.Combine(outside, "keep.txt")));
        Assert.Equal(["outside"], Directory.EnumerateFileSystemEntries(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Constructor_RefusesAPathThroughALink()
    {
        using var temp = new TempDirectory();
        string real = Directory.CreateDirectory(temp.File("real")).FullName;
        string link = temp.File("link");
        FileSystemLinks.CreateDirectoryLink(link, real);

        CliException error = Assert.Throws<CliException>(() => new DirectoryOutput(TestBudgets.Create(), Path.Combine(link, "pages")));

        Assert.Equal(ErrorCodes.OutputUnwritable, error.Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(real));
    }

    [Theory]
    [InlineData("")]
    [InlineData("sub/doc.png")]
    [InlineData("..")]
    [InlineData("doc.png.")]
    public void Write_RefusesANameThatIsNoPlainFileName(string name)
    {
        using var temp = new TempDirectory();
        using var output = new DirectoryOutput(TestBudgets.Create(), temp.File("pages"));
        Assert.Throws<ArgumentException>(() => output.Write(name, path => File.WriteAllText(path, "x")));
    }

    [Fact]
    public void Write_RefusesANameTheSetHasInAnyCase()
    {
        using var temp = new TempDirectory();
        using var output = new DirectoryOutput(TestBudgets.Create(), temp.File("pages"));
        output.Write("doc.1.png", path => File.WriteAllText(path, "one"));
        Assert.Throws<ArgumentException>(() => output.Write("DOC.1.PNG", path => File.WriteAllText(path, "x")));
    }

    private sealed class Faults(Action<PublicationFaultPoint> action) : IPublicationFaultInjector
    {
        public void Hit(PublicationFaultPoint point) => action(point);
    }
}
