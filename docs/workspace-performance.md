# Workspace startup measurement

The reference machine is a MacBook Pro (Mac14,10), Apple M2 Pro, 16 GB RAM, macOS 27.2.1. The Release build used .NET SDK 10.0.403 and Parley Core 0.5.1.

The isolated workspace contained 20 folders with one saved chat each, 200 turns per chat and 600 JSONL records per chat. A native Avalonia window opened with a saved chat selected. The timer ran from the managed entry point until all 20 sidebar rows were present and the command palette button was enabled.

Five separate application processes took 4,024 ms, 882 ms, 828 ms, 918 ms and 838 ms. The median was **882 ms**. The first process took **4,024 ms**. The operating system file cache was kept between processes.

A separate run held the startup chat's lease gate while opening the window. The sidebar and palette became available and switching projects released the pending selection. After switching through five more projects, reopening an evicted chat recovered its draft and rendered all 400 transcript lines. A separate session owner could acquire the cancelled startup chat's lease.
