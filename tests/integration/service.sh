#!/bin/bash
# (pwsh: Windows PowerShell 5.1 cannot enumerate \.pipe)
# Post-deploy check of the installed service: setup, proxy to both helpers, pipe ACL, helper watchdog.
# Usage: service.sh <setupCode|->   ("-" = already configured, just log in). Asks for the password (and 2FA code), or set PCC_PASSWORD.
B=${PCC_BASE:-http://127.0.0.1:47100}; J=(-H Content-Type:application/json -H X-PCC:1); CJ=$(mktemp)
. "$(dirname "$0")/login.sh"
fail=0; check() { if [ "$1" = "$2" ]; then echo "ok   $3"; else echo "FAIL $3 (got: $1)"; fail=1; fi; }
if [ "$1" != "-" ]; then
  [ -n "$PCC_PASSWORD" ] || { read -rsp 'Nuova password: ' PCC_PASSWORD </dev/tty; echo >&2; }
  P=${PCC_PASSWORD//\\/\\\\}; P=${P//\"/\\\"}
  check "$(curl -s -c $CJ -o /dev/null -w %{http_code} "${J[@]}" -d "{\"code\":\"$1\",\"password\":\"$P\"}" $B/api/auth/setup)" 200 "setup with one-time code"
else
  check "$(pcc_login)" 200 "login"
fi
U=$(curl -s -b $CJ $B/api/u/whoami); echo "     user helper: $U"
check "$(echo $U | grep -o '"session":[0-9]*')" '"session":1' "user helper reachable through proxy, console session"
D=$(curl -s -b $CJ $B/api/d/whoami); echo "     desktop helper: $D"
check "$(echo $D | grep -o 'SYSTEM')" 'SYSTEM' "desktop helper runs as SYSTEM"
check "$(curl -s -o /dev/null -w %{http_code} $B/api/u/whoami)" 401 "proxy requires a session"
R=$(pwsh -NoProfile -ExecutionPolicy Bypass -File "$(dirname "$0")/pipes.ps1" pipe)
case "$R" in *UnauthorizedAccess*) echo "ok   desktop helper pipe refuses non-SYSTEM clients";; *) echo "FAIL desktop pipe ACL ($R)"; fail=1;; esac
BEFORE=$(curl -s -b $CJ $B/api/events | grep -o "si è chiuso" | wc -l)
powershell -NoProfile -ExecutionPolicy Bypass -File "$(dirname "$0")/pipes.ps1" kill-user
sleep 14
U2=$(curl -s -b $CJ $B/api/u/whoami)
check "$(echo $U2 | grep -o '"session":[0-9]*')" '"session":1' "user helper restarted by watchdog after kill"
AFTER=$(curl -s -b $CJ $B/api/events | grep -o "si è chiuso" | wc -l)
[ "$AFTER" -gt "$BEFORE" ] && echo "ok   restart notified" || { echo "FAIL restart not notified"; fail=1; }
rm -f $CJ $CJ.h
[ $fail = 0 ] && echo "ALL OK" || echo "SOME FAILED"
