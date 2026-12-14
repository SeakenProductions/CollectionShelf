# Publishing a release

## First upload

1. Extract the project ZIP into a new folder. Confirm that `dist/CollectionShelf.exe` is present alongside the source files. You can double-click the executable to launch it immediately.
2. Choose a license before inviting people to reuse or redistribute the code. This source package leaves that choice to the repository owner. Add your chosen terms in a `LICENSE` file and link it from the README.
3. Test the included app locally. If you change the code, run `.\build.ps1 -Test` in PowerShell to rebuild the executable and run the offline checks. Include a public collection you can access in your checks. Confirm the post list, output names, playback, cancellation and repeat scans. Verify member access locally if you plan to support it.
4. Create an empty GitHub repository. You can start with a private repository while reviewing the first build. Keep your media, environment files, session values, user history, captured requests and local tool binaries outside the repository.
5. From the extracted source folder use GitHub Desktop or the commands below. Replace `YOUR-ACCOUNT` with the repository owner. Include `LICENSE` in the staged files if you added it.

```powershell
git init -b main
git add .github .gitattributes .gitignore assets dist/CollectionShelf.exe docs src tests build.ps1 README.md SECURITY.md
if (Test-Path -LiteralPath LICENSE) { git add LICENSE }
git diff --cached --check
git diff --cached --stat
git status --short
```

Confirm that `dist/CollectionShelf.exe` is the only staged file under `dist`. Review the remaining changes and check the author name and email in your own Git settings.

```powershell
git commit -m "Add CollectionShelf for Windows"
git remote add origin https://github.com/YOUR-ACCOUNT/CollectionShelf.git
git push -u origin main
```

## Distribute a Windows build

1. Check the **Build and test** run under **Actions**. Download its Windows artifact and extract the executable. The workflow builds and tests on Windows. It does not publish a release.
2. Test the exact executable you intend to distribute. If you sign it, sign before calculating the checksum. Include the output of `Get-FileHash -Algorithm SHA256 .\CollectionShelf.exe` in the release notes.
3. Create a version tag matching the version in `src/App.cs`, for example `v1.0.0`. Draft a release for that commit and attach the tested executable. Let users know whether it is signed. Describe the Windows and video-tool requirements and any live features you have verified.
4. Review the repository, visibility and release assets before publishing. Distribute the app separately from FFmpeg, ffprobe, settings and downloaded media.

For future releases, update the assembly version, review changes to the supported data formats and run the test suite again.
