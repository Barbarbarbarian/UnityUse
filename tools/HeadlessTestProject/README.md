Headless test host project for the NovaUnityUse package.

Do not open this in an interactive editor alongside another project unless needed;
its purpose is to be driven by `tools/headless-tests/run-tests.ps1` (Unity batchmode).

- `Packages/unity_use_package` is a junction to `<repo>/UnityUsePackage`,
  recreated by `setup.ps1` (junctions cannot be committed).
- `Library/`, `Temp/`, `Logs/` etc. are generated; ignored by the nested .gitignore.
- First run imports the package (~half a minute); later runs reuse the Library cache.
