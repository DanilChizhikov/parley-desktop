# Scripts

---
script: build.sh

description: Builds the solution using a local Parley Core project. With a runtime specified, publishes a self-contained app to `artifacts/parley-desktop/<configuration>/<runtime>/`.

Options:
- `-c` build configuration (`Debug` or `Release`, default `Release`)
- `-r` publish for `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64` or `linux-arm64`
- `-v` version override for a self-contained publish
- `-h` show usage

Env:
- `ParleyCoreProject` overrides the path to the Core `.csproj` (defaults to the `parley-core` checkout next to this repository)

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
