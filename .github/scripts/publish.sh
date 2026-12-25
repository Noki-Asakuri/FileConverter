#!/usr/bin/env bash
# Publish the installer given in parameter when the version is newer than the one of version.xml, then update version.xml
# so that the installed applications offer the upgrade. Can be run again after a failure.
set -euo pipefail
installer=$1
branch=integration
[ -s "$installer" ] || { echo "The installer $installer is missing or empty." >&2; exit 1; }

version=$(bash .github/scripts/version.sh)
short=${version%.0}
tag=v$short

commit=$(git rev-parse HEAD)
git fetch -q origin "$branch"
git checkout -q -B "$branch" FETCH_HEAD

published=$(sed -nE 's/.*<Latest Major="([0-9]+)" Minor="([0-9]+)" Patch="([0-9]+)".*/\1.\2.\3/p' version.xml)
[ -n "$published" ] || { echo "Can't read the version of version.xml." >&2; exit 1; }
if [ "$(printf '%s\n' "$published" "$version" | sort -V | tail -1)" = "$published" ]; then
    echo "Nothing to publish: the version is $version and $published is already published."
    exit 0
fi

name=FileConverter-$short-x64-setup.msi
work=$(mktemp -d)
cp "$installer" "$work/$name"
if state=$(gh release view "$tag" --json isDraft,assets --jq "\"\(.isDraft) \([.assets[] | select(.name == \"$name\")] | length)\""); then
    echo "The release $tag already exists (draft, installers: $state)."
    if [ "$state" != "false 1" ]; then
        # A previous run has been interrupted, and the installer may be only partially uploaded.
        gh release upload "$tag" "$work/$name" --clobber
        gh release edit "$tag" --draft=false --target "$commit"
    fi
else
    git show "$commit:CHANGELOG.md" | tr -d '\r' |
        awk -v title="## Version $short" '/^## /{ found = ($0 == title); next } found' > "$work/notes.md"
    gh release create "$tag" "$work/$name" --target "$commit" --title "File Converter $short" --notes-file "$work/notes.md"
fi

# Never offer an installer that can't be downloaded, or that is not the one of this build.
url=https://github.com/$GITHUB_REPOSITORY/releases/download/$tag/$name
curl -fsSL --retry 5 --retry-all-errors --retry-delay 5 -o "$work/downloaded.msi" "$url"
if ! cmp "$installer" "$work/downloaded.msi"; then
    echo "$url is not the installer of this build: another build has probably published it." >&2
    echo "Re-run only the publish job of that build. If that's not possible, delete the release and the tag $tag, then re-run this job." >&2
    echo "The tag of an immutable release can't be used again: raise the version instead." >&2
    exit 1
fi

# Last step: the installed applications read this file directly, and only run an installer that has this hash.
sha256=$(sha256sum "$installer" | cut -d' ' -f1)
IFS=. read -r major minor patch <<< "$version"
cat > version.xml <<XML
<Version>
    <Latest Major="$major" Minor="$minor" Patch="$patch"/>
    <URL>$url</URL>
    <SHA256>$sha256</SHA256>
</Version>
XML
git -c user.name='github-actions[bot]' -c user.email='41898282+github-actions[bot]@users.noreply.github.com' \
    commit -qm "Publish version $short" version.xml
git push -q origin "$branch"
echo "Version $short is published."
