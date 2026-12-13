# ProtonGcFix

BepInEx 5 plugin for Family Time Episode 4 (v130, Unity 6000.2.12).

On Proton 9 and newer, Wine can return a stack pointer from `GetThreadContext` that is not on that thread's stack ([bug 59333](https://bugs.winehq.org/show_bug.cgi?id=59333)). `GC_push_stack_for` in Unity's Boehm still walks the real stack, then returns `stack_end - sp` as the byte count it scanned. A garbage `sp` makes that count enormous. Boehm stores it in `GC_total_stacksize` and will not start another automatic collection until roughly that much has been allocated, so the managed heap grows until the process is killed.

In the Episode 4 runtime that return sits at RVA `0x4E5D1D`, on the "stack pointer out of range" path. The plugin matches the bytes there and replaces them with `mov rbp, rsi` plus padding, so the existing `sub rax, rbp` returns `stack_end - stack_min`. That is the range the function already pushes. It then forces a collection, in case a bad sample was stored before the plugin loaded.

A mismatch logs the bytes at that address and writes nothing. A game update that replaces `mono-2.0-bdwgc.dll` will miss on purpose.

The same bug can leave garbage in the registers Boehm scans as roots, so one collection may keep a few extra objects until the next pass. The patch leaves that alone. It only keeps the recorded stack size honest so later collections still run.

Every 30 seconds the log gets managed heap size, gen0 collection count, `mono_unity_gc_is_disabled`, and whether the patch is in place. The collection count should keep moving. If it sticks while the heap climbs, the patch did not land.

## Install

BepInEx has to be loading (Doorstop's `winhttp.dll` next to `FamilyTime.exe`). On Proton:

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

Copy `ProtonGcFix.dll` into `BepInEx/plugins`.

`BepInEx/config/familytime.protongcfix.cfg` has `Enabled`. Turn it off to skip the write. The 30 second log still runs.

## Build

`FamTimeDir` is the Episode 4 directory, the one that contains `FamilyTime.exe`.

```
dotnet build ProtonGcFix/ProtonGcFix.csproj -p:FamTimeDir="/path/to/Episode 4"
```

mcs against the game's own assemblies works too:

```
mcs -target:library -sdk:4 -optimize -out:ProtonGcFix.dll \
  -r:"$FamTimeDir/BepInEx/core/BepInEx.dll" \
  -r:"$FamTimeDir/FamilyTime_Data/Managed/UnityEngine.dll" \
  -r:"$FamTimeDir/FamilyTime_Data/Managed/UnityEngine.CoreModule.dll" \
  ProtonGcFix/Plugin.cs
```

Checked against the Episode 4 `mono-2.0-bdwgc.dll` from Unity 6000.2.12. Other episodes are a different binary.
