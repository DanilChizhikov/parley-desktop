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

The desktop client reads the public feed once the repository is public. While the repository is private, signed-in users can download installers through GitHub. The release workflow checks out the pinned Parley Core source commit, tests Desktop on Windows, macOS and Linux, and verifies the installers before publication. Ordinary pull requests and pushes run the Desktop and issue-status tests on Ubuntu.

To start a stable release using GitHub Actions, set `RELEASE_TOKEN` to a protected credential with permission to push the release branch and open its PR, then dispatch `release-start` on `master`. To start one manually, create `release/<version>` from `develop` (or `hotfix/<version>` from `master`), update `Directory.Build.props` to that version, and open a PR into `master`. Merge using a merge commit. If the token is unavailable, merge `master` back into `develop` manually after publication.
