using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.Sdk.IO.Budgets;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.Sdk.IO.Paths;
using Aspose.Cli.Sdk.IO.Publication;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

public sealed class InputSourceTests
{
    [Fact]
    public void OpenFiles_ShareTheInputBudget_AndAFailureEndsTheInvocation()
    {
        using var temp = new TempDirectory();
        File.WriteAllBytes(temp.File("first.bin"), [1, 2, 3, 4, 5]);
        File.WriteAllBytes(temp.File("second.bin"), [6, 7, 8, 9, 10]);
        var budgets = new ResourceBudgetLedger(new Dictionary<string, long> { [ResourceBudgetKinds.InputBytes] = 9 });
        using Stream first = new InputSource(budgets).OpenFile(temp.File("first.bin"));
        using Stream second = new InputSource(budgets).OpenFile(temp.File("second.bin"));
        Assert.Equal(5, first.Read(new byte[5]));
        CliException failure = Assert.Throws<CliException>(() => second.Read(new byte[5]));
        Assert.Equal(ErrorCodes.FileTooLarge, failure.Code);
        Assert.True(failure.IsInvocationFailure);
        Assert.Same(failure, Assert.Throws<CliException>(() => budgets.ThrowIfFailed()));
        Assert.Throws<CliException>(() => new SafeFileWriter(budgets).Write(temp.File("output.bin"), false,
            path => File.WriteAllBytes(path, [1])));
        Assert.False(File.Exists(temp.File("output.bin")));
    }

    [Fact]
    public void AnAuxiliaryInputThatCannotBeOpened_IsNamedByTheSdk()
    {
        using var temp = new TempDirectory();
        string image = temp.File("image.png");
        File.WriteAllBytes(image, [1, 2, 3]);
        var budgets = new ResourceBudgetLedger();
        // A path as an operation states it, not yet resolved; the error names the file it resolves to.
        string stated = Path.Combine(temp.Path, "images", "..", "image.png");
        using (new FileStream(image, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            CliException error = Assert.Throws<CliException>(() => new InputSource(budgets).ReadAllBytes(stated));
            Assert.Equal(ErrorCodes.FileLocked, error.Code);
            Assert.Equal(Path.GetFullPath(image), error.Details!["path"]!.GetValue<string>());
        }

        Assert.Equal([1, 2, 3], new InputSource(budgets).ReadAllBytes(image));
    }

    [Theory]
    [InlineData("images/a.png", true)]
    [InlineData("bad\0name.png", false)]
    public void ARelativeReference_ResolvesOnlyWhenItIsAPath(string reference, bool valid)
    {
        using var temp = new TempDirectory();

        string? full = PathResolver.TryResolve(temp.Path, reference);

        Assert.Equal(valid, full is not null);
    }
}
