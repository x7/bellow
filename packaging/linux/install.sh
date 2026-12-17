#!/bin/sh
set -e
here=$(cd "$(dirname "$0")" && pwd)
share=${XDG_DATA_HOME:-$HOME/.local/share}

mkdir -p "$HOME/.local/bin" "$HOME/.local/lib/bellow"
cp "$here/"* "$HOME/.local/lib/bellow/"
ln -sf "$HOME/.local/lib/bellow/bellow" "$HOME/.local/bin/bellow"
install -Dm644 "$here/bellow.desktop" "$share/applications/bellow.desktop"
sed -i "s|^Exec=bellow|Exec=$HOME/.local/bin/bellow|" "$share/applications/bellow.desktop"
echo "Bellow is in your app menu now."
