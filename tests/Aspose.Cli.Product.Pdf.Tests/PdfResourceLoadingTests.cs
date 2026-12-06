using System.Text.Json.Nodes;
using Aspose.Cli.Product.Pdf.Contracts;
using Aspose.Cli.Sdk.Errors;
using Aspose.Cli.TestKit;
using Aspose.Pdf;
using Xunit;

namespace Aspose.Cli.Product.Pdf.Tests;

public sealed class PdfResourceLoadingTests
{
    [Fact]
    public void HtmlConversion_RelativeImageHonorsTheOriginalDirectoryBoundary()
    {
        using var workspace = new TempWorkspace();
        string directory = workspace.File("本地 资源");
        Directory.CreateDirectory(directory);
        string input = Path.Combine(directory, "input.html");
        string output = workspace.File("local-image.pdf");
        File.WriteAllBytes(Path.Combine(directory, "brand.png"), ResourceHttpServer.Image);
        const string html = "<html><body><p>Local brand</p><img src=\"brand.png\" width=\"30\" height=\"30\"></body></html>";
        File.WriteAllText(input, html);
        byte[] original = File.ReadAllBytes(input);

        CliResult result = workspace.Run(
            ["pdf", "convert", input, "--out", output, "--output-format", "json"]);

        Assert.True(result.ExitCode == 0, result.StdErr);
        JsonNode response = JsonNode.Parse(result.StdOut)!;
        if (OperatingSystem.IsWindows())
        {
            Assert.DoesNotContain(response["warnings"]?.AsArray() ?? [],
                warning => warning!["code"]!.GetValue<string>() == "REMOTE_RESOURCES_BLOCKED");
            using var document = new Document(output);
            Assert.Contains(document.Pages[1].Resources.Images.Cast<XImage>(),
                image => image.Width == 1 && image.Height == 1);
            Assert.DoesNotContain(document.Pages[1].Resources.Images.Cast<XImage>(),
                image => image.Width == 32 && image.Height == 32);
        }
        else
        {
            // Platforms without a verified file-handle boundary must disclose the refusal.
            Assert.Contains(response["warnings"]!.AsArray(),
                warning => warning!["code"]!.GetValue<string>() == "REMOTE_RESOURCES_BLOCKED"
                    && warning["affectsCompleteness"]!.GetValue<bool>());
        }
        Assert.Equal(original, File.ReadAllBytes(input));
    }

    // Aspose.PDF.Drawing 26.8 requests http(s) resources before it consults
    // CustomLoaderOfExternalResources (gate PDF-HTML-EGRESS), and no scan of the HTML can tell
    // which addresses it will request: the first case hides the address from a scan inside a
    // decoy namespace declaration. The process's network gate blocks every request instead, and
    // the result lists what it blocked.
    [Theory]
    [InlineData("""<img alt='xmlns="' src={0}/decoy.png title='"'>""")]
    [InlineData("""<img src="{0}/image.png">""")]
    [InlineData("""<link rel="stylesheet" href="{0}/style.css">""")]
    [InlineData("""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="9" height="9"><image xlink:href="{0}/inline-svg.png" width="9" height="9"/></svg>""")]
    public async Task HtmlConversion_TheGateBlocksEveryRequestAndListsIt(string reference)
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string input = workspace.File("input.html");
        string output = workspace.File("output.pdf");
        File.WriteAllText(input, "<html><head></head><body><p>Local content</p>"
            + string.Format(System.Globalization.CultureInfo.InvariantCulture, reference, server.Url) + "</body></html>");

        CliResult result = workspace.Run(["pdf", "convert", input, "--out", output, "--output-format", "json"]);

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        Assert.True(result.ExitCode == 0, result.StdErr);
        JsonNode blocked = Assert.Single(JsonNode.Parse(result.StdOut)!["warnings"]!.AsArray(),
            warning => warning!["code"]!.GetValue<string>() == "REMOTE_RESOURCES_BLOCKED")!;
        Assert.Contains(server.Url, blocked["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.True(blocked["affectsCompleteness"]!.GetValue<bool>());
    }

    // Every other way HTML can name an address, script and a data: SVG included, reaches no
    // network either, and every request the importer attempts is listed. A scheme-relative
    // address resolves against the HTML file as a file share with a port, which no API opens,
    // so the importer requests nothing there; nor does it request the image a data: SVG names.
    [Theory]
    [InlineData("""<style>@import url('{0}/import.css');</style>""", true)]
    [InlineData("""<p style="background: url({0}/background.png)">styled</p>""", true)]
    [InlineData("""<img src="{1}/scheme-relative.png">""", false)]
    [InlineData("""<img src="{2}/entity.png">""", true)]
    [InlineData("""<style>p {{ background: url('\68\74\74\70\3a\2f\2f {3}/escaped.png'); }}</style>""", true)]
    [InlineData("""<base href="{0}/"><img src="relative.png">""", true)]
    [InlineData("""<script>var i = new Image(); i.src = 'http:/' + '/{3}/script.png';</script>""", true)]
    [InlineData("""<img src="missing.png" onerror="this.src = 'http:/' + '/{3}/handler.png'">""", true)]
    [InlineData("""<img src="data:image/svg+xml;base64,{4}" width="9" height="9">""", false)]
    public async Task HtmlConversion_ReachesNoNetworkAddress(string reference, bool listed)
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string host = server.Url["http://".Length..];
        string svg = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
            $"""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="9" height="9"><image xlink:href="{server.Url}/data-svg.png" width="9" height="9"/></svg>"""));
        string input = workspace.File("input.html");
        File.WriteAllText(input, "<html><head></head><body><p>Local content</p>"
            + string.Format(System.Globalization.CultureInfo.InvariantCulture, reference,
                server.Url, "//" + host, "http&#58;&#47;&#47;" + host, host, svg)
            + "</body></html>");

        CliResult result = workspace.Run(["pdf", "convert", input, "--out", workspace.File("output.pdf"), "--output-format", "json"]);

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        Assert.True(result.ExitCode == 0, result.StdErr);
        Assert.Equal(listed, (JsonNode.Parse(result.StdOut)!["warnings"]?.AsArray() ?? []).Any(
            warning => warning!["code"]!.GetValue<string>() == "REMOTE_RESOURCES_BLOCKED"));
    }

    // A supplied local stylesheet or SVG is parsed by the importer, which requests the
    // addresses it names before consulting the loader; the gate blocks them too.
    [Theory]
    [InlineData("style.css", "@import url('{0}/nested.css'); p {{ color: red; }}", """<link rel="stylesheet" href="style.css">""")]
    [InlineData("image.svg", """<svg xmlns="http://www.w3.org/2000/svg" width="9" height="9"><image href="{0}/nested.png" width="9" height="9"/></svg>""", """<img src="image.svg">""")]
    public async Task HtmlConversion_ALocalResourceThatNamesANetworkAddressReachesNoNetwork(string name, string resource, string markup)
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string input = workspace.File("input.html");
        File.WriteAllText(workspace.File(name), string.Format(System.Globalization.CultureInfo.InvariantCulture, resource, server.Url));
        File.WriteAllText(input, $"<html><head>{markup}</head><body><p>Local content</p></body></html>");

        CliResult result = workspace.Run(["pdf", "convert", input, "--out", workspace.File("output.pdf"), "--output-format", "json"]);

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        Assert.True(result.ExitCode == 0, result.StdErr);
    }

    [Fact]
    public async Task HtmlConversion_AcceptsNamespaceAndDocumentTypeIdentifiersWithoutRequestingThem()
    {
        using var fixture = new PdfEngineFixture();
        await using var server = new ResourceHttpServer();
        string input = fixture.File("input.xhtml.html");
        string output = fixture.File("output.pdf");
        File.WriteAllText(input, $"""
            <!DOCTYPE html PUBLIC "-//W3C//DTD XHTML 1.0 Strict//EN" "{server.Url}/xhtml1-strict.dtd">
            <html xmlns="{server.Url}/xhtml"><body><p>Local content</p>
            <svg xmlns="{server.Url}/svg" xmlns:xlink='{server.Url}/xlink' width="10" height="10"><rect width="5" height="5"/></svg>
            </body></html>
            """);

        PdfConvertResult result = PdfConvert.Run(fixture.Session, new PdfConvertRequest { Input = input, Output = TestOutput.At(output) });

        Assert.True(result.Outputs[0].SizeBytes > 0);
        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
    }

    // An SVG image fetches its external images with no resource hook in Aspose.PDF, whether it
    // is placed as a page image or stamped; the gate blocks the request and lists it.
    [Fact]
    public void HtmlConversion_ReportsOmittedLocalResourcesAndKeepsPermittedOnes()
    {
        Requires.Windows();
        using var fixture = new PdfEngineFixture();
        string directory = Directory.CreateDirectory(fixture.File("site")).FullName;
        string input = Path.Combine(directory, "input.html");
        string output = fixture.File("output.pdf");
        File.WriteAllBytes(Path.Combine(directory, "local.png"), ResourceHttpServer.Image);
        File.WriteAllBytes(fixture.File("outside.png"), ResourceHttpServer.Image);
        File.WriteAllText(input, """
            <html><body><p>Local content</p><img src="local.png" width="30" height="30">
            <img src="../outside.png" width="30" height="30"></body></html>
            """);

        PdfConvertResult result = PdfConvert.Run(fixture.Session, new PdfConvertRequest { Input = input, Output = TestOutput.At(output) });

        Assert.Contains(result.Warnings!, warning =>
            warning.Code == WarningCodes.RemoteResourcesBlocked && warning.AffectsCompleteness);
        using var document = new Document(output);
        Assert.Contains(document.Pages[1].Resources.Images.Cast<XImage>(),
            image => image.Width == 1 && image.Height == 1);
    }

    // By default the network gate blocked the request and lists it; the loader supplies nothing
    // in its place and keeps the SDK's default loader off.
    [Fact]
    public void HtmlImport_NetworkAddressThatReachesTheLoaderIsLeftToTheGate()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("input.html");
        File.WriteAllText(input, "<html><body>Local</body></html>");
        using var resources = new HtmlImportResources(input, ProductTestBudgets.Create<PdfModule>());

        Aspose.Pdf.LoadOptions.ResourceLoadingResult result = resources.Load("http://127.0.0.1:9/late.png");

        Assert.Empty(result.Data);
        Assert.False(result.LoadingCancelled);
        Assert.Empty(resources.Warnings);
    }

    // The engine requests resources on several threads, so the references the loader supplied
    // nothing for are listed by reference whatever order they came in: network addresses first.
    [Fact]
    public void HtmlImport_ListsTheReferencesItSuppliedNothingForByReference()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("input.html");
        File.WriteAllText(input, "<html><body>Local</body></html>");
        using var resources = new HtmlImportResources(input, ProductTestBudgets.Create<PdfModule>());

        foreach (string reference in new[] { "https://example.invalid/z.png", "z.png", "https://example.invalid/a.png", "a.png", "https://example.invalid/z.png" })
        {
            resources.Load(reference);
        }

        Assert.Equal(
            [("https://example.invalid/a.png", "a network address"), ("https://example.invalid/z.png", "a network address"), ("a.png", "not found"), ("z.png", "not found")],
            resources.NotSupplied()!["notSupplied"]!.AsArray()
                .Select(static item => (item!["reference"]!.GetValue<string>(), item["reason"]!.GetValue<string>())));
    }

    // Two local references whose full paths share their first 120 characters are two, each
    // written shortened as the warning writes it, its file name kept.
    [Fact]
    public void HtmlImport_ListsTwoReferencesThatShareALongPrefix_AsTwo()
    {
        using var fixture = new PdfEngineFixture();
        string input = fixture.File("input.html");
        File.WriteAllText(input, "<html><body>Local</body></html>");
        string folder = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(input)!)!, new string('d', 120));
        using var resources = new HtmlImportResources(input, ProductTestBudgets.Create<PdfModule>());

        resources.Load(new Uri(Path.Combine(folder, "region.png")).AbsoluteUri);
        resources.Load(new Uri(Path.Combine(folder, "product.png")).AbsoluteUri);

        string product = Path.Combine(folder, "product.png");
        string region = Path.Combine(folder, "region.png");
        Assert.Equal(
            [(product[..60] + "..." + product[^60..], "outside the input folder"), (region[..60] + "..." + region[^60..], "outside the input folder")],
            resources.NotSupplied()!["notSupplied"]!.AsArray()
                .Select(static item => (item!["reference"]!.GetValue<string>(), item["reason"]!.GetValue<string>())));
    }

    /// <summary>
    /// A page that names an image beside it and one of the same file name outside its folder: the
    /// engine asks for the two on threads of its own, and each is listed as a resource of its own,
    /// the one outside by its full path, with its own reason whichever is asked for first.
    /// </summary>
    [Fact]
    public void HtmlConversion_ListsTwoImagesThatShareAFileName_AsTwo()
    {
        using var workspace = new TempWorkspace();
        Directory.CreateDirectory(workspace.File("page"));
        string input = workspace.File("page/input.html");
        string elsewhere = workspace.File(Path.Combine("elsewhere", "x.png"));
        File.WriteAllText(input, $"""<html><body><img src="x.png"><img src="{elsewhere}"></body></html>""");

        CliResult result = workspace.Run(["pdf", "convert", input, "--out", workspace.File("page/out.pdf")]);

        Assert.True(result.ExitCode == 0, result.StdErr);
        string listed = string.Join(", ", new[] { $"{elsewhere} (outside the input folder)", "x.png (not found)" }.Order(StringComparer.Ordinal));
        Assert.Contains(
            $"2 resource(s) the document references were omitted: {listed}.",
            JsonNode.Parse(result.StdOut)!["warnings"]!.AsArray().Select(static warning => warning!["message"]!.GetValue<string>()));
    }

    /// <summary>
    /// Each reference of a page the CLI does not let the engine read is left out and named, in the
    /// loader's warning or the gate's (KNOWN-ISSUES PDF-HTML-FILE-REQUEST), the image beside the
    /// page is read and named in neither, and nothing is fetched.
    /// </summary>
    [Fact]
    public async Task HtmlConversion_LeavesOutAndNamesEachReferenceItDoesNotRead()
    {
        using var workspace = new TempWorkspace();
        await using var server = new ResourceHttpServer();
        string folder = workspace.File("page");
        UnreadReferences.WriteFiles(folder);
        File.WriteAllText(Path.Combine(folder, "input.html"),
            $"<html><body><p>Page</p>{string.Concat(UnreadReferences.References(server.Url).Select(static source => $"<img src=\"{source}\">"))}</body></html>");

        CliResult result = workspace.Run(["pdf", "convert", Path.Combine(folder, "input.html"), "--out", Path.Combine(folder, "out.pdf"), "--output-format", "json"]);

        Assert.True(server.RequestCount == 0, string.Join("; ", server.Requests));
        UnreadReferences.AssertLeftOutAndNamed(result, warnings: 2);
    }

    /// <summary>
    /// An import the engine fails is the engine's error, exit 6, whose details name the references
    /// the loader supplied nothing for, and it writes nothing.
    /// </summary>
    [Fact]
    public void HtmlConversion_ThatTheEngineFails_NamesTheReferencesItSuppliedNothingFor()
    {
        using var workspace = new TempWorkspace();
        string folder = workspace.File("page");
        UnreadReferences.WriteFiles(folder);
        File.WriteAllText(Path.Combine(folder, "fonts.html"), """
            <html><head><style>@font-face { font-family: F; src: url(http://127.0.0.1:9/f.woff2); } p { font-family: F; }</style></head>
            <body><p>Text</p><img src="beside.png"><img src="missing.png"><img src="../outside.png"></body></html>
            """);

        CliResult result = workspace.Run(["pdf", "convert", Path.Combine(folder, "fonts.html"), "--out", Path.Combine(folder, "fonts.pdf"), "--output-format", "json"]);

        Assert.True(result.ExitCode == 6, result.StdOut + result.StdErr);
        JsonNode error = JsonNode.Parse(result.StdErr)!["error"]!;
        Assert.Equal("ENGINE_ERROR", error["code"]!.GetValue<string>());
        string named = error["details"]!["notSupplied"]!.ToJsonString();
        Assert.All(new[] { "f.woff2", "missing.png", "outside.png" }, name => Assert.Contains(name, named, StringComparison.Ordinal));
        Assert.DoesNotContain(UnreadReferences.Beside, named, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(folder, "fonts.pdf")));
    }

    // A document must not read a local file outside its input directory: a sentinel image
    // beside it, named by a plain path, a UNC path to the same file (an SMB request) or a file
    // URI, must not appear in the output.
    public static TheoryData<string, string> HtmlUses
    {
        get
        {
            TheoryData<string, string> uses = Combine(["inline-svg", "data-svg", "img", "local-svg"]);
            // A local SVG can also climb out of the input directory by a relative path.
            uses.Add("local-svg", "relative");
            return uses;
        }
    }

    // A regression guard: the HTML importer reads none of these files on the stage branch either.
    [Theory]
    [MemberData(nameof(HtmlUses))]
    public void HtmlConversion_ReadsNoFileOutsideTheInputDirectory(string use, string form)
    {
        using var workspace = new TempWorkspace();
        string reference = Sentinel(workspace, form);
        string svg = SvgNaming(reference);
        string body = use switch
        {
            "inline-svg" => svg,
            "data-svg" => $"""<img src="data:image/svg+xml;base64,{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg))}" width="200" height="200">""",
            "local-svg" => """<img src="image.svg" width="200" height="200">""",
            _ => $"""<img src="{reference}" width="200" height="200">""",
        };
        File.WriteAllText(workspace.File("in/image.svg"), svg);
        File.WriteAllText(workspace.File("in/input.html"), $"<html><body>{body}</body></html>");

        CliResult result = workspace.Run("pdf", "convert", "in/input.html", "--out", "in/output.pdf", "--output-format", "json");

        // A data URI image is blocked as a remote resource (REMOTE_RESOURCES_BLOCKED), so it draws no SVG.
        AssertNoSentinel(workspace, result, svg: use is not "img" and not "data-svg");
    }

    private static readonly SkiaSharp.SKColor SentinelColor = new(19, 215, 165);

    private static TheoryData<string, string> Combine(string[] uses)
    {
        var data = new TheoryData<string, string>();
        foreach (string use in uses)
        {
            foreach (string form in new[] { "path", "unc", "file-uri" })
            {
                data.Add(use, form);
            }
        }

        return data;
    }

    // Writes a solid sentinel image outside the input directory "in" and returns the reference.
    private static string Sentinel(TempWorkspace workspace, string form)
    {
        Directory.CreateDirectory(workspace.File("in"));
        string path = workspace.File("secret/sentinel.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var bitmap = new SkiaSharp.SKBitmap(40, 40))
        {
            bitmap.Erase(SentinelColor);
            using SkiaSharp.SKData png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, png.ToArray());
        }

        string full = Path.GetFullPath(path);
        string unc = $@"\\localhost\{full[0]}${full[2..]}";
        if (form == "unc")
        {
            // The case proves something only where the administrative share reaches the file.
            bool reachable;
            try
            {
                reachable = File.ReadAllBytes(unc).AsSpan().SequenceEqual(File.ReadAllBytes(full));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                reachable = false;
            }

            Assert.SkipUnless(reachable, $"The administrative share does not reach the sentinel image at {unc}.");
        }

        return form switch
        {
            "path" => full,
            "unc" => unc,
            "relative" => "../secret/sentinel.png",
            _ => new Uri(full).AbsoluteUri,
        };
    }

    private static string SvgNaming(string reference) =>
        $"""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="200" height="200"><rect width="200" height="200" fill="rgb(40,70,210)"/><image xlink:href="{System.Security.SecurityElement.Escape(reference)}" x="0" y="0" width="200" height="200"/></svg>""";

    // A refused command writes nothing; a written output must not show the sentinel's pixels, and
    // shows the SVG's own control rectangle where it draws the SVG, so the SVG was not dropped whole.
    private static void AssertNoSentinel(TempWorkspace workspace, CliResult result, bool svg)
    {
        string output = workspace.File("in/output.pdf");
        if (result.ExitCode != 0)
        {
            Assert.False(File.Exists(output), result.StdErr);
            return;
        }

        CliResult rendered = workspace.Run("pdf", "render", output, "--pages", "1", "--dpi", "72", "--out", "in/page.png");
        Assert.True(rendered.ExitCode == 0, rendered.StdErr);
        using SkiaSharp.SKBitmap page = SkiaSharp.SKBitmap.Decode(workspace.File("in/page.png"));
        int sentinel = page.Pixels.Count(static pixel =>
            Math.Abs(pixel.Red - SentinelColor.Red) < 8 && Math.Abs(pixel.Green - SentinelColor.Green) < 8
            && Math.Abs(pixel.Blue - SentinelColor.Blue) < 8);
        Assert.True(sentinel == 0, $"The output shows {sentinel} pixels of the sentinel image outside the input directory.");
        int control = page.Pixels.Count(static pixel => Math.Abs(pixel.Red - 40) < 8 && Math.Abs(pixel.Green - 70) < 8 && Math.Abs(pixel.Blue - 210) < 8);
        Assert.True(!svg || control > 0, "The output shows none of the SVG's own rectangle, so the SVG itself was left out.");
    }

    /// <summary>A TLS endpoint with a self-signed certificate that counts the connections it accepts.</summary>
    private sealed class TlsListener : IAsyncDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener = new(System.Net.IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly System.Security.Cryptography.X509Certificates.X509Certificate2 _certificate;
        private readonly Task _accepting;
        private int _connections;

        public TlsListener()
        {
            using var key = System.Security.Cryptography.RSA.Create(2048);
            var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                "CN=127.0.0.1", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            _certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                created.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx), null);
            _listener.Start();
            Port = ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;
            _accepting = Accept();
        }

        public int Port { get; }

        public int Connections => Volatile.Read(ref _connections);

        private async Task Accept()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    System.Net.Sockets.TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    Interlocked.Increment(ref _connections);
                    _ = Task.Run(async () =>
                    {
                        using (client)
                        using (var tls = new System.Net.Security.SslStream(client.GetStream()))
                        {
                            try
                            {
                                await tls.AuthenticateAsServerAsync(_certificate).WaitAsync(TimeSpan.FromSeconds(10));
                                byte[] response = System.Text.Encoding.ASCII.GetBytes(
                                    $"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: {ResourceHttpServer.Image.Length}\r\nConnection: close\r\n\r\n");
                                await tls.WriteAsync(response);
                                await tls.WriteAsync(ResourceHttpServer.Image);
                            }
                            catch (Exception exception) when (exception is IOException or System.Security.Authentication.AuthenticationException or TimeoutException)
                            {
                                // An engine that distrusts the certificate ends the handshake; the connection still arrived.
                            }
                        }
                    });
                }
            }
            catch (Exception exception) when (_stop.IsCancellationRequested && exception is OperationCanceledException or System.Net.Sockets.SocketException)
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _accepting;
            _stop.Dispose();
            _certificate.Dispose();
        }
    }

}
