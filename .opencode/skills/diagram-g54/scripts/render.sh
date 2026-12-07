#!/usr/bin/env bash
# usage: scripts/render.sh <diagram.puml>  -> renders png+svg via Kroki, checks syntax and A4 fit (height/width <= 1.40)
set -e
p="$1"; n="${p%.puml}"
sed -i -E 's/^(\s*)(alt|opt|loop|else|group) ~\[(.*)\]$/\1\2 \3/' "$p"
grep -q maxMessageSize "$p" || sed -i 's/^skinparam sequenceMessageAlign left$/&\nskinparam maxMessageSize 170/' "$p"
for e in png svg; do curl -s -X POST "https://kroki.io/plantuml/$e" -H "Content-Type: text/plain" --data-binary @"$p" -o "$n.$e"; done
d=$(file "$n.png" | sed 's/.*data, //;s/, 8.*//'); w=${d%% x*}; h=${d##*x }
r=$(awk "BEGIN{printf \"%.2f\", $h/$w}")
err=$(grep -c 'Syntax Error\|is ignored' "$n.svg" || true)
echo "$n ${w}x${h} ratio=$r a4_height_cm=$(awk "BEGIN{printf \"%.1f\", 17*$h/$w}") errors=$err"
awk "BEGIN{exit !($r > 1.40)}" && echo "TOO TALL: split this diagram" || true
