# Working on Moneywork

You can [open an issue](https://github.com/gregorymohacsi/moneywork/issues) with steps from the fictional household, what happened and what you expected. Include the app version. Please use invented names and amounts. Keep real statements, receipts, screenshots, paths, logs, credentials and money files out of issues and pull requests.

## Build on Windows x64

Install Git, a recent stable Rust toolchain for `x86_64-pc-windows-msvc` supporting Rust 2024, Visual Studio Build Tools with Desktop development with C++, Windows 10 or 11 SDK including `Windows.winmd`, and .NET Framework 4.8. The build uses the Framework64 C# compiler and the Windows SDK. The Rust build compiles SQLite from the locked dependencies.

From PowerShell with Cargo on your path, run the following commands.

```powershell
git clone https://github.com/gregorymohacsi/moneywork.git
Set-Location moneywork
.\build.ps1 -Release
.\bin\Moneywork.exe
```

For a faster development build, omit `-Release`. The desktop needs the adjacent engine. Run the tests on an interactive Windows desktop.

```powershell
cargo test --locked -j 2
.\tools\test-desktop.ps1
```

The desktop checks use temporary fictional files. The quick-start check opens the demo and imports the included statement into a new file, then verifies the saved entries after reopening. The protection check exercises encrypted backup and recovery, rotation, the integrity check, full JSON export, undo and screen privacy. The card check covers the standalone wizard, file balances, recorded interest, scenario choices, regional formats and unchanged ledger. The CSV check covers remapping, saved preferences, cancellation, split amounts and an exact reimport. Other checks exercise Home, the register and Investing. The script prints the folder containing its results and rendered screens.

## Where to make changes

| Location | Responsibility |
| --- | --- |
| `src/` | Rust ledger, SQLite, imports, reports, projections and tests |
| `src/sample.rs` | The generated household, scheduled bills and scenario |
| `desktop/` | WPF interface, local engine session and workflow checks |
| `examples/` | Practice data shipped with the portable app |
| `fixtures/programme/` | Synthetic cash-flow calculation cases |
| `tools/` | Desktop verification and packaging |
| `docs/` | GitHub Pages site, getting-started guide and fictional screenshots |

Keep financial calculations in the engine and test them independently of the interface. Keep the desktop offline by default. Only an explicit ASB preview may use the fixed Akahu account endpoint. All automated checks must use fictional data and an injected offline reader. Never read real credentials in tests. For a pull request, use a focused branch, describe what changes for a user and list the checks you ran.

## Make a release checkpoint

1. Update the version in `Cargo.toml` and the desktop assembly attributes in `desktop/Moneywork.cs` and refresh the workspace package entry in `Cargo.lock`. Update the release notes and examples in the guide. Check the diff for any personal data and run the engine tests.
2. From a reviewed clean commit, run `.\tools\package.ps1`. This builds the release executables, gathers dependency notices, creates the ZIP and SHA-256 file in `dist` and tests the extracted ZIP. Inspect the archive and the rendered welcome and home screens. Only fictional data belongs here.
3. Push the reviewed commit. Tag that commit as `vX.Y.Z` and publish a GitHub release with the matching ZIP and `.sha256`. Attach those two files individually. Keep local development folders and test output out of the release.
4. Download the release without signing in, verify its checksum, extract it and run `.\tools\test-desktop.ps1 -Folder 'path to extracted folder' -Suite quickstart`. If a correction is required, publish a new version so existing tags remain stable.

The website is published from `main/docs`. After publishing the binaries, update download links, size and version in `docs/index.html`. Check the [live site](https://gregorymohacsi.github.io/moneywork/) on both desktop and mobile. Keep screenshots fictional. The static page also runs locally by opening `docs/index.html` directly.

## Licence

Contributions are made under the project's [MIT licence](LICENSE). Rust dependencies retain their own licences. The package includes third-party notices generated from Cargo metadata and the applicable crate licence files.
