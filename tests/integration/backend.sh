#!/bin/bash
# Session 2 backend endpoints: modes, sessions, TOTP disable guard, wake checks (read-only: no fix, no sleep/shutdown test).
# Usage (Git Bash, dev server running): source tests/dev.sh; bash tests/integration/backend.sh
source "$(dirname "$0")/../dev.sh"; B=${PCC_BASE:-$B}
fail=0
check() { if echo "$2" | grep -q -- "$3"; then echo "ok   $1"; else echo "FAIL $1: $2"; fail=1; fi; }

check "auth state has mode" "$(curl -s $B/api/auth/state)" '"mode":"active"'
check "mode get" "$(api $B/api/mode)" '"jobs":'
check "pause 5 min" "$(api -X POST -d '{"mode":"paused","minutes":5}' $B/api/mode)" '"mode":"paused","until":[0-9]'
check "bad mode" "$(api -X POST -d '{"mode":"x"}' $B/api/mode -w ' %{http_code}')" ' 400'
check "resume" "$(api -X POST -d '{"mode":"active"}' $B/api/mode)" '"mode":"active","until":null'

check "sessions list" "$(api $B/api/auth/sessions)" '"current":true'
check "revoke needs confirm" "$(api -X POST -d '{"all":true}' $B/api/auth/sessions/revoke -w ' %{http_code}')" ' 403'
api -X POST -d '{"password":"password-di-prova"}' $B/api/auth/confirm -o /dev/null
O=$(mktemp)
curl -s -c $O -o /dev/null -H Content-Type:application/json -H X-PCC:1 -d '{"password":"password-di-prova"}' $B/api/auth/login
check "revoke others" "$(api -X POST -d '{"all":true}' $B/api/auth/sessions/revoke)" '"revoked":[1-9]'
check "revoked cookie refused" "$(curl -s -b $O -o /dev/null -w '%{http_code}' $B/api/mode)" '401'
check "unknown id" "$(api -X POST -d '{"id":"000000000000"}' $B/api/auth/sessions/revoke -w ' %{http_code}')" ' 404'
check "totp disable when off" "$(api -X POST -d '{"code":"123456"}' $B/api/auth/totp/disable -w ' %{http_code}')" ' 409'

W=$(api $B/api/power/wake)
for id in ethernet magic s5 armed faststartup eee bios router vpn; do check "wake check $id" "$W" "\"id\":\"$id\""; done
check "wake fix whitelist" "$(api -X POST -d '{"id":"eee"}' $B/api/power/wake/fix -w ' %{http_code}')" ' 400'
check "wake test kind" "$(api -X POST -d '{"kind":"x"}' $B/api/power/wake/test -w ' %{http_code}')" ' 400'
check "wake manual" "$(api -X POST -d '{"id":"vpn","done":true}' $B/api/power/wake/manual)" '"id":"vpn","label":"[^"]*","state":"ok"'
api -X POST -d '{"id":"vpn","done":false}' $B/api/power/wake/manual -o /dev/null
# bodies without the expected fields are a 400, not a 500
check "wake confirm without kind" "$(api -X POST -d '{}' $B/api/power/wake/confirm -w ' %{http_code}')" ' 400'
check "app update without id" "$(api -X POST -d '{}' $B/api/u/apps/updates -w ' %{http_code}')" ' 400'
rm -f $O
[ $fail = 0 ] && echo "ALL OK"
exit $fail
