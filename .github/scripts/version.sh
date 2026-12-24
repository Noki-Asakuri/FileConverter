#!/usr/bin/env bash
# Print the version of the application (major.minor.patch), after checking that it is the same everywhere.
set -euo pipefail

version=$(grep -oP '<Package .*?\bVersion="\K[0-9]+\.[0-9]+\.[0-9]+(?=")' Installer/Product.wxs)

check() {
    if [ "$2" != "$version" ]; then
        echo "The version is $version in Installer/Product.wxs but '$2' in $1." >&2
        exit 1
    fi
}

check Installer/Installer.wixproj "$(grep -oP '<ProductVersion>\K[^<]+' Installer/Installer.wixproj)"
assembly=Application/FileConverter/Properties/AssemblyInfo.cs
check "$assembly (AssemblyVersion)" "$(grep -oP '^\[assembly: AssemblyVersion\("\K[0-9.]+(?=\.0"\))' $assembly)"
check "$assembly (AssemblyFileVersion)" "$(grep -oP '^\[assembly: AssemblyFileVersion\("\K[0-9.]+(?=\.0"\))' $assembly)"
application=Application/FileConverter/Application.xaml.cs
check "$application" "$(for part in Major Minor Patch; do grep -oP "\b$part = \K[0-9]+" $application; done | paste -sd.)"

# The changelog omits a patch number of 0.
if ! grep -qxF "## Version ${version%.0}" <(tr -d '\r' < CHANGELOG.md); then
    echo "CHANGELOG.md has no '## Version ${version%.0}' section." >&2
    exit 1
fi

echo "$version"
