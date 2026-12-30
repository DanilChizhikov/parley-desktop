# Desktop releases

The release workflow publishes to this repository's GitHub Releases. The Stable and Beta downloads select separate update channels. Each installer keeps its channel and architecture for updates.

| Channel | Version | Publication |
| --- | --- | --- |
| Stable | `major.minor.patch` | Latest release after a matching `release/` or `hotfix/` PR is merged into `master` |
| Beta | Next patch with `-beta.<workflow run number>` | Prerelease from the manual `release` workflow on `develop` |

There are six runtimes (`win`, `osx` and `linux`, each with `x64` and `arm64`). Each has package ID `Parley.Desktop-<rid>`, feed `releases.<rid>-<channel>.json` and a full `.nupkg`. The feed names the package and records its byte length and SHA-256. Installers use the same version and runtime in their filenames.

Windows uses `Setup.exe`, macOS uses `.pkg` and Linux uses AppImage. macOS packages are distributed without Developer ID or notarization, and Windows packages are distributed without Authenticode. Gatekeeper or SmartScreen may block these packages depending on the system policy.

Linux releases also include `parley-desktop_<version>_amd64.deb` and `parley-desktop_<version>_arm64.deb`. Install the matching file with `apt install ./<file>.deb`. Stable releases include a `PKGBUILD` for `parley-desktop-bin`, with SHA-256 checks for both architectures. Build it with `makepkg -si` in a dedicated directory. Use APT or pacman for subsequent updates to these packages.

Parley checks for updates in the background on launch from a supported installer or AppImage. A prepared update installs after a normal quit. **Restart to update** closes the app through the same save flow and restarts it afterward. Workspace settings, keychain entries and project chat histories are outside the application installation. Linux AppImages need write access to the image's location.

The desktop client reads public GitHub Releases. Packaging uses the bundled `lib/Parley.Core.dll`, runs tests on Windows, macOS and Linux, and verifies the installers before publication. Ordinary pull requests and pushes run the Desktop and workflow tests on Ubuntu.

## Stable release

1. Add the newest entry at the top of [CHANGELOGS.md](../CHANGELOGS.md) on `develop`. Use a unique heading such as `## [0.6.0] - 2026-12-14` with a calendar date, followed by user-facing Markdown notes. Use level-three headings for categories. The first entry supplies both the version and the release notes.
2. Configure the repository Actions secret `RELEASE_TOKEN` with access to push branches and open pull requests (Contents and Pull requests write access, plus Workflows write access when updating workflows). Use a token that triggers CI on the resulting PR.
3. Run **release-start** on `master` with source `develop`. The workflow copies the version into `Directory.Build.props` on `release/X.Y.Z` and opens a PR into `master`. A retry reuses an identical branch and the existing PR. If the branch differs, inspect it before proceeding.
4. Wait for **release-preflight** on the PR. It validates the release version, runs Desktop tests on Windows, macOS and Linux, builds all six runtimes, and verifies the installers and AUR recipe. If a check fails, open the failed job from the PR Checks tab and fix the release branch. The workflow reruns when you push a fix.
5. Merge using a merge commit once the required check passes. The release workflow reads the merged changelog again, verifies the branch and build version, packages all six runtimes and publishes tag `X.Y.Z` with the selected changelog section, installer and update download links, SHA-256 of every staged asset and a comparison with an earlier ancestor tag when available. Editing the PR description does not change the published notes.
6. Check the release assets and the automatic back-merge into `develop`. Resolve the back-merge PR if there are conflicts. Without the token, merge `master` back manually.

For a hotfix, prepare the new changelog entry and fixes on `master` before selecting source `master`. This creates `hotfix/X.Y.Z`. Alternatively, create a release or hotfix branch manually, update its changelog and matching `Directory.Build.props`, and open the PR into `master`.

## Beta release

Run **release** on `develop`. The workflow increments the patch from the first changelog entry and appends the run number, e.g. `0.6.1-beta.42` for `0.6.0`. Beta releases use GitHub-generated changelog notes compared with the preceding stable ancestor tag when available, in the same download and checksum layout, and leave the stable entry and build properties unchanged. A retry verifies the actual published files and regenerated notes without replacing the public release.
