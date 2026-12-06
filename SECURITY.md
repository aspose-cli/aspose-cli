# Security Policy

Report vulnerabilities privately through
[GitHub private vulnerability reporting](https://github.com/aspose-cli/aspose-cli/security/advisories/new),
never in a public issue. Name the affected revision and platform, and include a minimal synthetic
reproduction. Do not attach customer documents, passwords, tokens or license contents.

## Boundaries

Each boundary names the tests that check it, and `SecurityClaimsTests` keeps those names current.

- **Network.** Documents never cause network requests. Every command passes one network gate
  before it runs, in every process that runs it, which blocks the http, https, ftp and file
  requests of the document engines. External resources are read only from ordinary local
  files beneath the input directory, and each omitted or blocked resource is reported; see
  [KNOWN-ISSUES.md](KNOWN-ISSUES.md). Exception, an engine defect: from Aspose.Cells 26.10.0,
  `cells render` and `cells convert` to PDF or XPS read the files and paths that an SVG picture
  stored in the workbook names, wherever they are, and report nothing (CELLS-SVG-RENDER in
  [KNOWN-ISSUES.md](KNOWN-ISSUES.md)).
  Checked by: `PdfResourceLoadingTests`, `CellsResourceTests`,
  `SlidesResourceLoadingTests`, `WordsResourceTests`, `SvgReferencesTests`,
  `NetworkGateTests`, `LocalDocumentResourceLoaderTests`, `VerifiedResourceReadTests`,
  `IsolationMatrixTests`, `OutputScanTests`.
- **Files.** A write goes to a private staging directory beside its target and replaces the
  target only when it is complete. A write that fails puts each target back as it was; when it
  cannot, the error says where each target stands: `OUTPUT_PUBLICATION_PARTIAL` for files, and
  `OUTPUT_UNWRITABLE` with the original's path for the Skill directory `skill install` replaces.
  While a file is being replaced, another process can find it missing for an instant. A change
  another process makes to a target after the last check before its replacement is not detected
  and can be lost, whether the write completes or is put back. A run that is killed can leave
  its staging directory, named `.aspose-publication-*`. A command that writes a set of files
  writes them into the new directory that `--out-dir` names, which must not exist, and creates
  it only when it writes a file; when the command fails, it deletes the files it wrote and the
  directories it created. For md and html5, whose files the engine names, every file that appears
  in the directory while the command runs counts as one it wrote: a failure deletes it and a
  success lists it in `outputs`. While it runs, another process can see part of the set; a run
  that is killed, or one that cannot delete a file another process holds open, leaves part of the
  set in the directory, and the latter's error names it (`details.directory`). Extraction and inputs are
  bounded by resource budgets, and the per-user install and PATH state are guarded by
  interprocess locks. No command writes over its own input unless asked to edit in place.
  Checked by: `AtomicOutputSetWriterTests`, `AtomicNewDirectoryWriterTests`,
  `DirectoryOutputTests`, `DirectoryOutputContractTests`,
  `SafeFileWriterTests`, `ResourceBudgetLedgerTests`,
  `PdfArtifactWorkflowTests.ExtractAttachments_LaterBudgetFailureDeletesWhatItWrote`,
  `CustomerInstallerPowerShellTests.Install_WhileAnotherProcessHoldsTheDirectoryLock_ChangesNothingUntilItIsReleased`,
  `OutputIsInputContractTests`, `PublicationOwnershipTests`, `OwnershipMatrixTests`.
- **Secrets.** License contents and passwords never enter logs or results, and an installed
  license file is readable only by the current user. A run without a license says so in its
  result's license mode.
  Checked by: `HostSecretTests`,
  `DecisionOwnershipTests.D5_SecretType_RedactsItsTextAndJson`,
  `LicenseManagementTests.LicenseContents_NeverEnterResultsOrDiagnostics`,
  `LicenseInstallerTests.InstalledLicense_InASharedFolder_IsReadableOnlyByTheCurrentUser`,
  `LicenseManagementTests.InstalledLicense_InASharedConfigurationDirectory_IsReadableOnlyByTheCurrentUser`,
  `LicenseModeTests`, `EvaluationOwnershipTests`.

## Releases

Releases are published on GitHub over HTTPS. The installer checks the downloaded archive against
the size and SHA-256 in the release's `RELEASE-MANIFEST.json`, and every installed file against
the package's `SHA256SUMS`; a mismatch installs nothing. This proves
integrity, not the publisher's identity, which rests on the GitHub repository. A release for
another product or runtime is rejected, as is a downgrade or a different build with the same
version. Only the installer's explicit `-DevelopmentPackage` switch, which
`scripts/install-local.ps1` passes, may replace any build.
