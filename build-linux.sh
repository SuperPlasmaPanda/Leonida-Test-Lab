#!/bin/sh
# Builds the Test Lab for Linux (needs the .NET 10 SDK: https://dotnet.microsoft.com/download) and packs its download:
#   src/bin/Lab-linux/leonida-test-lab                 the program, one file with .NET inside
#   src/bin/leonida-test-lab-<version>-linux-x64.tar.gz    what a release offers (Updates.IsOurs knows it by its end)
set -e
cd "$(dirname "$0")"
dotnet publish src/Ltl.App.Avalonia -c Release
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Directory.Build.props)
into=src/bin/pack-linux/leonida-test-lab
rm -rf src/bin/pack-linux; mkdir -p "$into"
cp src/bin/Lab-linux/leonida-test-lab CHANGELOG.md AGENTS.md "$into/"; cp LICENSE "$into/LICENSE.txt"
mkdir "$into/font-licenses"; cp src/Ltl.App.Avalonia/Fonts/*-LICENSE.txt "$into/font-licenses/"   # (their makers ask for it)
tar -C src/bin/pack-linux -czf "src/bin/leonida-test-lab-$version-linux-x64.tar.gz" leonida-test-lab
echo; echo "Built: src/bin/leonida-test-lab-$version-linux-x64.tar.gz"
