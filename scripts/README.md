# Scripts

---
script: build.sh

description: Verifies the pinned Parley Core package and builds the solution. With a runtime specified, publishes a self-contained app to `artifacts/parley-desktop/<configuration>/<runtime>/`.

Options:
- `-c` build configuration (`Debug` or `Release`, default `Release`)
- `-r` publish for `win-x64`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64` or `linux-arm64`
- `-v` version override for a self-contained publish
- `-h` show usage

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
