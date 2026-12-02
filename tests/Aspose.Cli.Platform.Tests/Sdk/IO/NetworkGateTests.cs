using System.Net;
using System.Net.Sockets;
using Aspose.Cli.Sdk.Contracts;
using Aspose.Cli.Sdk.IO.Input;
using Aspose.Cli.TestKit;
using Xunit;

namespace Aspose.Cli.Sdk.Tests.IO;

/// <summary>
/// The gate blocks the ftp and file requests of an engine as it blocks http and https, whatever
/// the invocation's network access, and lets a file through only when a resource loader
/// permitted it.
/// </summary>
[Collection(ProcessNetworkGateCollection.Name)]
public sealed class NetworkGateTests
{
#pragma warning disable SYSLIB0014 // Document engines request resources through WebRequest; the gate is checked the same way.
    [Fact]
    public void FtpAndFileRequests_AreBlockedUnlessALoaderPermittedTheFile()
    {
        using var workspace = new TempWorkspace();
        string outside = workspace.File("outside.txt");
        File.WriteAllText(outside, "OUTSIDE-SENTINEL");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var ftp = new Uri($"ftp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/resource.png");
            var file = new Uri(outside);

            {
                NetworkGate.Admit();

                WebException ftpRefusal = Assert.Throws<WebException>(() => WebRequest.Create(ftp).GetResponse());
                WebException fileRefusal = Assert.Throws<WebException>(() => WebRequest.Create(file).GetResponse());

                Assert.Contains("blocked", ftpRefusal.Message, StringComparison.Ordinal);
                Assert.Contains("blocked", fileRefusal.Message, StringComparison.Ordinal);
                Assert.False(listener.Pending(), "An ftp request reached the network.");
                Warning warning = Assert.IsType<Warning>(NetworkGate.Warning);
                Assert.Equal(WarningCodes.RemoteResourcesBlocked, warning.Code);
                Assert.Contains(ftp.GetLeftPart(UriPartial.Path), warning.Message, StringComparison.Ordinal);
                // With no input folder, a file is named by its full path.
                Assert.Contains(outside, warning.Message, StringComparison.Ordinal);
            }

            NetworkGate.Permit(outside);
            using (WebResponse response = WebRequest.Create(file).GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                Assert.Equal("OUTSIDE-SENTINEL", reader.ReadToEnd());
            }
            // A permitted file is no longer reported as omitted; the blocked ftp request still is.
            string listed = Assert.IsType<Warning>(NetworkGate.Warning).Message;
            Assert.DoesNotContain("outside.txt", listed, StringComparison.Ordinal);
            Assert.Contains(ftp.GetLeftPart(UriPartial.Path), listed, StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
            // The gate stays installed for the process; a new admission clears what this test listed.
            NetworkGate.Admit();
        }
    }

    /// <summary>
    /// A file request names a host when a document references a share, such as
    /// <c>\\localhost\pipe\name</c>: the gate blocks it whatever the host is called, before the
    /// request opens the path, which a pipe of the test's own would see.
    /// </summary>
    [Fact]
    public async Task FileRequestsWithAHost_AreBlockedBeforeTheyOpenAnything()
    {
        string name = "aspose-cli-gate-" + Guid.NewGuid().ToString("N");
        var server = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        Task connected = server.WaitForConnectionAsync();
        Uri[] hosted =
        [
            new(@"\\localhost\pipe\" + name),
            new("file://localhost/pipe/" + name),
            new("file://Server/share/x.png"),
            new("file://127.0.0.1/c$/x.png"),
            new("file://2130706433/c$/x.png"),
            new("file://[::1]/c$/x.png"),
            new("file://xn--bcher-kva.example/share/x.png"),
            new("file://1password.example/share/x.png"),
        ];
        try
        {
            NetworkGate.Admit();

            foreach (Uri uri in hosted)
            {
                WebException refusal = Assert.Throws<WebException>(() => WebRequest.Create(uri).GetResponse());
                Assert.Contains("blocked", refusal.Message, StringComparison.Ordinal);
            }

            await Task.Delay(250);
            Assert.False(connected.IsCompleted, "A blocked file request opened the pipe it names.");
            string listed = Assert.IsType<Warning>(NetworkGate.Warning).Message;
            Assert.Contains(name, listed, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await server.DisposeAsync();
            NetworkGate.Admit();
        }
    }
    /// <summary>
    /// The warning names a blocked file as the input's resource loader names it: relative to the
    /// input's folder below it and by its full path elsewhere, so two files that share a name are two.
    /// </summary>
    [Fact]
    public void BlockedFiles_AreNamedBelowTheInputFolderOrByTheirFullPaths()
    {
        using var workspace = new TempWorkspace();
        string input = workspace.File("in/input.html");
        Directory.CreateDirectory(Path.GetDirectoryName(input)!);
        File.WriteAllText(input, "<html></html>");
        string below = workspace.File("in/images/below.png");
        string first = workspace.File("one/same.png");
        string second = workspace.File("two/same.png");
        // Two whose full paths share their first 120 characters: two names, each written shortened.
        string region = workspace.File(Path.Combine(new string('d', 120), "region.png"));
        string product = workspace.File(Path.Combine(new string('d', 120), "product.png"));
        foreach (string file in new[] { below, first, second, region, product })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "png");
        }
        try
        {
            NetworkGate.Admit();
            using var loader = new LocalDocumentResourceLoader(input, TestBudgets.Create());

            foreach (string file in new[] { below, first, second, region, product })
            {
                Assert.Throws<WebException>(() => WebRequest.Create(new Uri(file)).GetResponse());
            }

            string[] named = [.. new[] { Path.Combine("images", "below.png"), Path.GetFullPath(first), Path.GetFullPath(second), region, product }
                .Order(StringComparer.Ordinal).Select(static name => name.Length <= 120 ? name : name[..60] + "..." + name[^60..])];
            Assert.Equal(
                $"5 resource(s) outside the input were blocked or removed before the document engine could read them: {string.Join(", ", named)}.",
                Assert.IsType<Warning>(NetworkGate.Warning).Message);
        }
        finally
        {
            NetworkGate.Admit();
        }
    }

    /// <summary>
    /// An engine requests resources on several threads, so the warning lists what the gate
    /// blocked by the names it gives, whatever order the requests came in, and then what was
    /// withheld, by name too; of more than it names, it names the first by name.
    /// </summary>
    [Fact]
    public void BlockedAndWithheldReferences_AreListedByName()
    {
        using var workspace = new TempWorkspace();
        string input = workspace.File("input.html");
        File.WriteAllText(input, "<html></html>");
        try
        {
            NetworkGate.Admit();
            using var loader = new LocalDocumentResourceLoader(input, TestBudgets.Create());
            foreach (Uri uri in new Uri[] { new("ftp://example.invalid/z.png"), new(workspace.File("m.png")), new("ftp://example.invalid/a.png"), new(workspace.File("b.png")) })
            {
                Assert.Throws<WebException>(() => WebRequest.Create(uri).GetResponse());
            }
            NetworkGate.Withhold(["https://example.invalid/y.png", "https://example.invalid/c.png"]);

            Assert.Equal(
                "6 resource(s) outside the input were blocked or removed before the document engine could read them: b.png, ftp://example.invalid/a.png, ftp://example.invalid/z.png, m.png, https://example.invalid/c.png, https://example.invalid/y.png.",
                Assert.IsType<Warning>(NetworkGate.Warning).Message);

            NetworkGate.Admit();
            foreach (int index in Enumerable.Range(0, 22).Reverse())
            {
                Assert.Throws<WebException>(() => WebRequest.Create(new Uri($"ftp://example.invalid/{index:D2}.png")).GetResponse());
            }

            string listed = string.Join(", ", Enumerable.Range(0, 20).Select(static index => $"ftp://example.invalid/{index:D2}.png"));
            Assert.Equal(
                $"22 resource(s) outside the input were blocked or removed before the document engine could read them: {listed}, and 2 more.",
                Assert.IsType<Warning>(NetworkGate.Warning).Message);
        }
        finally
        {
            NetworkGate.Admit();
        }
    }
#pragma warning restore SYSLIB0014
}
