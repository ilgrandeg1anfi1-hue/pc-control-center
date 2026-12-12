#!/bin/bash
# Files API round trip in a throwaway folder under %TEMP%. Usage: source tests/dev.sh; bash tests/integration/files.sh [base]
# Moves one 5-byte file to the user's recycle bin (to test that path); everything else is deleted permanently.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"; source "$ROOT/tests/dev.sh"; B=${1:-$B}
fail=0; ok() { if [ "$1" = "$2" ]; then echo "ok   $3"; else echo "FAIL $3 (got '$1', want '$2')"; fail=1; fi; }
T="$(cygpath -w "$TEMP")\pcc-files-test"; TJ=$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T")
q() { python -c "import urllib.parse,sys;print(urllib.parse.quote(sys.argv[1]))" "$1"; }
# writing files runs code at the next sign-in (Startup folder, profiles): the password first, as for the remote desktop (AuthApi.MayControl)
printf 'x' > $S/w.txt
ok "$(curl -s -b $CJ -H X-PCC:1 -o /dev/null -w '%{http_code}' --data-binary @$S/w.txt "$B/api/u/files/upload?dir=$(q "$(cygpath -w "$TEMP")")&name=pcc-should-not-exist.txt")" 403 "upload asks for password"
ok "$(api -s -o /dev/null -w '%{http_code}' -d '{}' $B/api/auth/control)" 403 "remote control asks for password"
api -s -o /dev/null -d '{"password":"password-di-prova"}' $B/api/auth/confirm
ok "$(api -s -o /dev/null -w '%{http_code}' -d '{}' $B/api/auth/control)" 200 "remote control after confirm"
api -o /dev/null -d "{\"paths\":[$TJ]}" $B/api/u/files/delete-permanent
P=$(cygpath -w "$TEMP")
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"path\":$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$P"),\"name\":\"pcc-files-test\"}" $B/api/u/files/mkdir)" 200 mkdir
head -c 300000 /dev/urandom > $S/up.bin
ok "$(curl -s -b $CJ -H X-PCC:1 -o /dev/null -w '%{http_code}' --data-binary @$S/up.bin "$B/api/u/files/upload?dir=$(q "$T")&name=video.bin")" 200 upload
ok "$(curl -s -b $CJ -H X-PCC:1 -o /dev/null -w '%{http_code}' --data-binary @$S/up.bin "$B/api/u/files/upload?dir=$(q "$T")&name=video.bin")" 409 "upload refuses overwrite"
printf '<script>alert(1)</script>' > $S/x.html
curl -s -b $CJ -H X-PCC:1 -o /dev/null --data-binary @$S/x.html "$B/api/u/files/upload?dir=$(q "$T")&name=x.html"
ok "$(api -s "$B/api/u/files/list?path=$(q "$T")" | python -c "import json,sys;print(sorted(e['name'] for e in json.load(sys.stdin)['entries']))")" "['video.bin', 'x.html']" list
ok "$(api -s -r 100-199 -o $S/part -w '%{http_code}' "$B/api/u/files/raw?path=$(q "$T\video.bin")")" 206 "range request"
ok "$(cmp <(tail -c +101 $S/up.bin | head -c 100) $S/part && echo same)" same "range bytes match"
H=$(api -s -D - -o /dev/null "$B/api/u/files/raw?path=$(q "$T\x.html")" | tr -d '\r')
ok "$(echo "$H" | grep -i '^content-type' | cut -d' ' -f2-)" "text/plain; charset=utf-8" "html served as text"
ok "$(echo "$H" | grep -ic '^content-security-policy: sandbox')" 1 "raw responses sandboxed"
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"path\":$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T\x.html"),\"name\":\"y.txt\"}" $B/api/u/files/rename)" 200 rename
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"path\":$TJ,\"name\":\"sub\"}" $B/api/u/files/mkdir)" 200 "mkdir sub"
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"paths\":[$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T\video.bin")],\"dest\":$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T\sub"),\"copy\":true}" $B/api/u/files/transfer)" 200 copy
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"paths\":[$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T\sub")],\"dest\":$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T\sub"),\"copy\":false}" $B/api/u/files/transfer)" 400 "no move into itself"
ok "$(api -s "$B/api/u/files/list?path=$(q "$T\sub")" | python -c "import json,sys;print([e['size'] for e in json.load(sys.stdin)['entries']])")" "[300000]" "copied size"
printf 'hello' > $S/r.txt; curl -s -b $CJ -H X-PCC:1 -o /dev/null --data-binary @$S/r.txt "$B/api/u/files/upload?dir=$(q "$T")&name=pcc-recycle-test.txt"
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"paths\":[$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T\pcc-recycle-test.txt")]}" $B/api/u/files/delete)" 200 "delete to recycle bin"
ok "$(test -e "$(cygpath -u "$T")/pcc-recycle-test.txt" && echo present || echo gone)" gone "recycled file gone"
ok "$(api -s -o /dev/null -w '%{http_code}' "$B/api/u/files/list?path=$(q '\?\C:\Windows')")" 400 "device path rejected"
# a file uploaded or renamed to a device name (NUL) used to vanish with a 200
ok "$(curl -s -b $CJ -H X-PCC:1 -o /dev/null -w '%{http_code}' --data-binary @$S/r.txt "$B/api/u/files/upload?dir=$(q "$T")&name=nul")" 400 "device name refused on upload"
# a long but valid name: the temp file name used to add 44 characters and pass the 255 limit (500)
ok "$(curl -s -b $CJ -H X-PCC:1 -o /dev/null -w '%{http_code}' --data-binary @$S/r.txt "$B/api/u/files/upload?dir=$(q "$T")&name=$(printf 'a%.0s' {1..230}).txt")" 200 "upload with a 234-character name"
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"path\":$(python -c "import json,sys;print(json.dumps(sys.argv[1]))" "$T\y.txt"),\"name\":\"NUL\"}" $B/api/u/files/rename)" 400 "device name refused on rename"
ok "$(test -e "$(cygpath -u "$T")/y.txt" && echo present || echo gone)" present "renamed file kept"
ok "$(api -s -o /dev/null -w '%{http_code}' "$B/api/u/files/thumb?path=$(q 'C:\Windows\explorer.exe')")" 200 thumbnail
# a new sign-in has not re-entered the password
CJ2=$S/dev2.cookies; curl -s -c $CJ2 -o /dev/null -H Content-Type:application/json -H X-PCC:1 -d '{"password":"password-di-prova"}' $B/api/auth/login
ok "$(curl -s -b $CJ2 -H Content-Type:application/json -H X-PCC:1 -o /dev/null -w '%{http_code}' -d "{\"paths\":[$TJ]}" $B/api/u/files/delete-permanent)" 403 "permanent delete asks for password"
api -s -o /dev/null -d '{"password":"password-di-prova"}' $B/api/auth/confirm
ok "$(api -s -o /dev/null -w '%{http_code}' -d "{\"paths\":[$TJ]}" $B/api/u/files/delete-permanent)" 200 "permanent delete after confirm"
ok "$(test -e "$(cygpath -u "$T")" && echo present || echo gone)" gone "test folder removed"
[ $fail = 0 ] && echo "ALL OK" || echo FAILED
