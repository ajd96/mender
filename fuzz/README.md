# Fuzzing

SharpFuzz harnesses for the ER7 parser (`er7`), escaping (`escape`), the MLLP framer (`mllp`), the path parser (`path`) and the transform compiler and engine (`transform`).

## Run with libFuzzer (Linux)

```bash
dotnet tool install --global SharpFuzz.CommandLine
dotnet publish fuzz/Mender.Hl7.Fuzz -c Release -o fuzz/out
sharpfuzz fuzz/out/Mender.Hl7.V2.dll
sharpfuzz fuzz/out/Mender.Hl7.Transport.Mllp.dll
sharpfuzz fuzz/out/Mender.Hl7.V2.Transform.dll
# Get libfuzzer-dotnet from https://github.com/Metalnem/libfuzzer-dotnet/releases
./libfuzzer-dotnet --target_path=fuzz/out/Mender.Hl7.Fuzz --target_arg=er7 fuzz/Mender.Hl7.Fuzz/corpus
```

Seed the `er7` corpus with the files in `tests/corpus/v2` and the others from `fuzz/seeds/<target>`. Any crash becomes a regression test in `tests/`.

The [nightly workflow](../.github/workflows/nightly.yml) runs every harness for one hour each night and uploads any crash as an artifact; start it by hand from the Actions tab with a shorter time if needed.

The design calls for a nightly one-hour run per harness and a 24-hour run per harness before 1.0.
