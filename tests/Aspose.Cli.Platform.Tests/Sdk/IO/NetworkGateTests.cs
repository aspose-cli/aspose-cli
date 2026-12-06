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
                Assert.Equal([outside, ftp.OriginalString], warning.Resources);
                Assert.Equal(2, warning.Count);
            }

            NetworkGate.Permit(outside);
            using (WebResponse response = WebRequest.Create(file).GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                Assert.Equal("OUTSIDE-SENTINEL", reader.ReadToEnd());
            }
            // A permitted file is no longer reported as omitted; the blocked ftp request still is.
            Assert.Equal([ftp.OriginalString], Assert.IsType<Warning>(NetworkGate.Warning).Resources);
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
            Assert.Contains(Assert.IsType<Warning>(NetworkGate.Warning).Resources!, address => address.Contains(name, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await server.DisposeAsync();
            NetworkGate.Admit();
        }
    }

    /// <summary>
    /// The warning lists each blocked request and each withheld reference once by the address the
    /// engine gave, its query and fragment kept, in ordinal order whatever order the engine's
    /// threads asked in, and counts all of them past the 20 it lists.
    /// </summary>
    [Fact]
    public void BlockedAndWithheldAddresses_AreListedAsGiven()
    {
        using var workspace = new TempWorkspace();
        try
        {
            NetworkGate.Admit();
            foreach (Uri uri in new Uri[] { new("ftp://example.invalid/z.png?token=t#f"), new(workspace.File("m.png")), new("ftp://example.invalid/a.png"), new(workspace.File("b.png")), new("ftp://example.invalid/a.png") })
            {
                Assert.Throws<WebException>(() => WebRequest.Create(uri).GetResponse());
            }
            NetworkGate.Withhold(["https://example.invalid/y.png?sig=s", "https://example.invalid/c.png", "https://example.invalid/c.png"]);

            Warning warning = Assert.IsType<Warning>(NetworkGate.Warning);
            Assert.Equal(
                new[] { workspace.File("b.png"), workspace.File("m.png"), "ftp://example.invalid/a.png", "ftp://example.invalid/z.png?token=t#f", "https://example.invalid/c.png", "https://example.invalid/y.png?sig=s" }
                    .Order(StringComparer.Ordinal),
                warning.Resources!);
            Assert.Equal(6, warning.Count);

            NetworkGate.Admit();
            foreach (int index in Enumerable.Range(0, 22).Reverse())
            {
                Assert.Throws<WebException>(() => WebRequest.Create(new Uri($"ftp://example.invalid/{index:D2}.png")).GetResponse());
            }

            warning = Assert.IsType<Warning>(NetworkGate.Warning);
            Assert.Equal(Enumerable.Range(0, 20).Select(static index => $"ftp://example.invalid/{index:D2}.png"), warning.Resources);
            Assert.Equal(22, warning.Count);
        }
        finally
        {
            NetworkGate.Admit();
        }
    }
#pragma warning restore SYSLIB0014
}
