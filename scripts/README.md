# Scripts

---
script: build.sh

description: Builds the solution using the bundled Parley Core assembly by default. With a runtime specified, publishes a self-contained app to `artifacts/parley-desktop/<configuration>/<runtime>/`.

Options:
- `-c` build configuration (`Debug` or `Release`, default `Release`)
- `-r` publish for `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64` or `linux-arm64`
- `-v` version override for a self-contained publish
- `-h` show usage

Env:
- `ParleyCoreProject` optionally selects a local Core `.csproj` by absolute path

example:

```sh
./scripts/build.sh
./scripts/build.sh -r osx-arm64
```

___

---
script: run.sh

description: Builds and starts Parley Desktop. Use Bash on Windows, macOS or Linux.

Options:
- `-c` build configuration (`Debug` or `Release`, default `Release`)
- `-s` start an existing build
- `-h` show usage
- `-- <args>` pass arguments to Desktop

Env:
- `ParleyCoreProject` selects a local Core `.csproj` by absolute path. When unset, `run.sh` builds with the sibling `parley-core` project if present. Set it to an empty value to build with the bundled DLL.

example:

```sh
./scripts/run.sh
./scripts/run.sh -c Debug
./scripts/run.sh -s
```

___

---
script: package-linux.sh

description: Uses `dpkg-deb` on Linux to package an existing self-contained Release build in `artifacts/parley-desktop/deb/`.

Options:
- `-r` published runtime (`linux-x64` or `linux-arm64`, required)
- `-v` release version (required)
- `-h` show usage

> [!IMPORTANT]
> Replaces the Debian package for the same runtime and version in the output directory.

example:

```sh
./scripts/build.sh -r linux-x64 -v 0.1.0
./scripts/package-linux.sh -r linux-x64 -v 0.1.0
```

___

---
script: aur-recipe.sh

description: Renders a `PKGBUILD` to stdout from both Debian packages of the given stable version. Requires `sha256sum` and a directory containing the two packages.

Options:
- `-v` stable release version (required)
- `-h` show usage

example:

```sh
./scripts/aur-recipe.sh -v 0.1.0 artifacts/parley-desktop/deb
```

___

---
script: capture-readme.sh

description: Builds the headless screenshot utility and renders the current Desktop UI in isolated preview scenarios. Uses the actual Avalonia controls and sample data; no running desktop window or provider sign-in is needed.

Options:
- `-s` capture only `showcase`, `agents`, `lead`, `images` or `usages` (default: all five)
- `-o` output directory (default: `docs/`, relative paths resolve from the repository root)
- `-h` show usage

Env:
- `ParleyCoreProject` optionally selects a local Core `.csproj` by absolute path

> [!IMPORTANT]
> Replaces the selected `parley-*.png` files after all requested scenes have rendered successfully. Removes its own temporary preview directories on exit.

example:

```sh
./scripts/capture-readme.sh
./scripts/capture-readme.sh -s lead -o artifacts/screenshots
```

___
