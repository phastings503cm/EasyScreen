#!/usr/bin/env bash
# Prints the next release version (without the "v"), worked out from the
# latest vX.Y.Z tag and the commits made since it:
#
#   major  a commit says "BREAKING CHANGE" or "[major]"
#   minor  a commit subject starts with "Add", "Feat" or "New", or says "[minor]"
#   patch  anything else
#
# Usage: scripts/next-version.sh [auto|patch|minor|major]
#
# Also prints, on stderr, the previous tag and the number of commits since it.
set -euo pipefail

BUMP="${1:-auto}"
LAST_TAG="$(git tag --list 'v[0-9]*.[0-9]*.[0-9]*' --sort=-v:refname | head -n 1)"
if [[ -z "$LAST_TAG" ]]; then
  LAST="0.0.0"
  RANGE="HEAD"
else
  LAST="${LAST_TAG#v}"
  RANGE="$LAST_TAG..HEAD"
fi
LAST="${LAST%%-*}" # drop any pre-release suffix
IFS=. read -r MAJOR MINOR PATCH <<<"$LAST"

SUBJECTS="$(git log --format='%s' "$RANGE")"
MESSAGES="$(git log --format='%s%n%b' "$RANGE")"
COUNT="$(git rev-list --count "$RANGE")"

if [[ "$BUMP" == "auto" ]]; then
  if grep -qE 'BREAKING CHANGE|\[major\]' <<<"$MESSAGES"; then
    BUMP="major"
  elif grep -qiE '^(add|feat|new)([ (:!]|$)|\[minor\]' <<<"$SUBJECTS"; then
    BUMP="minor"
  else
    BUMP="patch"
  fi
fi

case "$BUMP" in
  major) MAJOR=$((MAJOR + 1)); MINOR=0; PATCH=0 ;;
  minor) MINOR=$((MINOR + 1)); PATCH=0 ;;
  patch) PATCH=$((PATCH + 1)) ;;
  *) echo "error: unknown bump '$BUMP' (use auto, patch, minor or major)" >&2; exit 1 ;;
esac

echo "previous tag: ${LAST_TAG:-none}, commits since: $COUNT, bump: $BUMP" >&2
echo "$MAJOR.$MINOR.$PATCH"
