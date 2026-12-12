#!/bin/bash
# Security checks against the installed service (threat model in docs/internal/PLAN.md, not published). Read-only apart from two short-lived
# logins and one cmd terminal (closed at sign-out).
# Usage: security.sh   (asks for the password, and the 2FA code if enabled, twice; or set PCC_PASSWORD). Wait 1 min between runs:
# the brute-force check locks loopback for 30 s.
B=${PCC_BASE:-http://127.0.0.1:47100}; CJ=$(mktemp)
. "$(dirname "$0")/login.sh"
pcc_password; pcc_pw=${PCC_PASSWORD//\\/\\\\}; pcc_pw=${pcc_pw//\"/\\\"} # JSON-escaped, for /api/auth/confirm
fail=0; check() { if [ "$1" = "$2" ]; then echo "ok   $3"; else echo "FAIL $3 (got: $1)"; fail=1; fi; }
code() { curl -s -o /dev/null -w %{http_code} "$@"; }
J=(-H Content-Type:application/json)

# listening sockets: loopback only
L=$(pwsh -NoProfile -c "Get-NetTCPConnection -State Listen -OwningProcess (Get-Process pcc).Id -ErrorAction SilentlyContinue | ForEach-Object LocalAddress | Sort-Object -Unique" | tr -d '\r' | tr '\n' ' ')
check "$(echo $L | tr ' ' '\n' | grep -v -E '^(127\.0\.0\.1|::1)?$' | wc -l)" 0 "listens on loopback only ($L)"

# no session
for u in /api/metrics /api/u/files/roots /api/u/agents /api/d/display /api/jobs /api/u/term; do check "$(code $B$u)" 401 "no session: $u"; done
check "$(code -H Upgrade:websocket -H Connection:Upgrade -H Sec-WebSocket-Version:13 -H Sec-WebSocket-Key:dGhlIHNhbXBsZSBub25jZQ== $B/ws/u/term/1)" 401 "no session: terminal websocket"
check "$(code -H Upgrade:websocket -H Connection:Upgrade -H Sec-WebSocket-Version:13 -H Sec-WebSocket-Key:dGhlIHNhbXBsZSBub25jZQ== $B/ws/d/stream)" 401 "no session: remote desktop stream"

check "$(pcc_login)" 200 "login"
# cookie flags
H=$(grep -i '^set-cookie' $CJ.h | tr -d '\r')
case "$H" in *[Hh]ttp[Oo]nly*[Ss]ecure*|*[Ss]ecure*[Hh]ttp[Oo]nly*) case "$H" in *[Ss]ame[Ss]ite=[Ss]trict*) echo "ok   cookie HttpOnly, Secure, SameSite=Strict";; *) echo "FAIL samesite ($H)"; fail=1;; esac;; *) echo "FAIL cookie flags ($H)"; fail=1;; esac
case "$H" in *[Ee]xpires*|*[Mm]ax-[Aa]ge*) echo "FAIL cookie persists ($H)"; fail=1;; *) echo "ok   session cookie not persistent";; esac

# CSRF and cross origin
check "$(code -b $CJ "${J[@]}" -d '{}' $B/api/u/agents)" 403 "POST without X-PCC header refused"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -H Origin:https://evil.example -d '{}' $B/api/u/agents)" 403 "cross-origin POST refused"
check "$(code -b $CJ -H Origin:https://evil.example -H Upgrade:websocket -H Connection:Upgrade -H Sec-WebSocket-Version:13 -H Sec-WebSocket-Key:dGhlIHNhbXBsZSBub25jZQ== $B/ws/u/term/1)" 403 "cross-origin websocket refused"
# DNS rebinding (a name resolved to 127.0.0.1: Origin and Host agree) and Funnel (a public client) never reach the API
check "$(code -H Host:evil.example -H Origin:http://evil.example "${J[@]}" -H X-PCC:1 -d '{"password":"x"}' $B/api/auth/login)" 403 "rebinding host refused"
# X-Forwarded-For is believed only from tailscaled: a local process cannot pose as the phone (or as a public Funnel client)
check "$(code -H X-Forwarded-For:100.64.0.7 $B/api/auth/state)" 403 "X-Forwarded-For from a local process refused (tailnet address)"
check "$(code -H X-Forwarded-For:203.0.113.7 $B/api/auth/state)" 403 "X-Forwarded-For from a local process refused (public address)"
# the port is reserved in Windows: nobody else can listen on it while the service is stopped (port squatting)
R=$(netsh int ipv4 show excludedportrange protocol=tcp | tr -d '\r' | grep -E '^\s*47100\s+47100')
check "$([ -n "$R" ] && echo reserved)" reserved "port 47100 reserved for the service ($R)"
R=$(pwsh -NoProfile -c "try { \$l = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Any, 47100); \$l.Start(); \$l.Stop(); 'bound' } catch { 'refused' }" | tr -d '\r')
check "$R" refused "another program cannot listen on port 47100"

# password re-entry for sensitive actions
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"action":"cancel"}' $B/api/power)" 403 "power needs the password again"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"paths":["C:\\pcc-nonexistent"]}' $B/api/u/files/delete-permanent)" 403 "permanent delete needs the password again"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"name":"x","file":"cmd.exe","args":""}' $B/api/u/actions)" 403 "custom action needs the password again"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"name":"x","dir":"C:\\","profile":"full"}' $B/api/u/agents/projects)" 403 "agent project needs the password again"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{}' $B/api/auth/totp/begin)" 403 "2FA setup needs the password again"
# what can run a program: the remote desktop (Win+R), keys, Ctrl+Alt+Del, writing files (Startup folder)
check "$(code -b $CJ -H Upgrade:websocket -H Connection:Upgrade -H Sec-WebSocket-Version:13 -H Sec-WebSocket-Key:dGhlIHNhbXBsZSBub25jZQ== --max-time 5 $B/ws/d/stream)" 403 "remote desktop needs the password again"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"codes":["MetaLeft","KeyR"]}' $B/api/d/keys)" 403 "keys need the password again"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{}' $B/api/remote/sas)" 403 "Ctrl+Alt+Del needs the password again"
check "$(code -b $CJ -H X-PCC:1 --data-binary x "$B/api/u/files/upload?dir=C%3A%5CUsers%5CPublic&name=pcc-should-not-exist.txt")" 403 "upload needs the password again"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"path":"C:\\Users\\Public","name":"pcc-x"}' $B/api/u/files/mkdir)" 403 "new folder needs the password again"

# path checks (device, UNC, traversal into protected folders)
check "$(code -b $CJ "$B/api/u/files/list?path=%5C%5C.%5CPhysicalDrive0")" 400 "device path refused"
check "$(code -b $CJ "$B/api/u/files/list?path=%5C%5Clocalhost%5Cc%24")" 400 "UNC path refused"
R=$(code -b $CJ "$B/api/u/files/raw?path=C%3A%5CProgramData%5CPCControlCenter%5Cpcc.db"); check "$([ "$R" = 403 ] || [ "$R" = 404 ] && echo hidden)" hidden "service database not readable by the user ($R)"

# security headers
HD=$(curl -s -D - -o /dev/null $B/ | tr -d '\r')
case "$HD" in *"Content-Security-Policy: default-src 'self'; script-src 'self'"*) echo "ok   CSP without inline scripts";; *) echo "FAIL CSP"; fail=1;; esac
case "$HD" in *"X-Content-Type-Options: nosniff"*) echo "ok   nosniff";; *) echo "FAIL nosniff"; fail=1;; esac

# terminals: owned by the session that opened them; another session (a new sign-in included) attaches only after the password,
# and signing out closes them. Needs a second sign-in (with 2FA: wait for the next code).
WS=(-H Upgrade:websocket -H Connection:Upgrade -H Sec-WebSocket-Version:13 -H Sec-WebSocket-Key:dGhlIHNhbXBsZSBub25jZQ== --max-time 3)
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d "{\"password\":\"$pcc_pw\"}" $B/api/auth/confirm)" 200 "password re-entered"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"path":"C:\\Users\\Public\\..\\..\\Windows","name":"pcc-x"}' $B/api/u/files/mkdir)" 400 "traversal into Windows refused"
TID=$(curl -s -b $CJ "${J[@]}" -H X-PCC:1 -d '{"shell":"cmd","cols":80,"rows":24}' $B/api/u/term | grep -o '"id":[0-9]*' | cut -d: -f2)
check "$([ -n "$TID" ] && echo opened)" opened "terminal opened ($TID)"
check "$(code -b $CJ "${WS[@]}" $B/ws/u/term/$TID)" 101 "the owner session attaches"
CJ1=$CJ; CJ=$(mktemp); echo "Second sign-in (another session):"
check "$(pcc_login)" 200 "second login"
CJ2=$CJ; CJ=$CJ1
check "$(code -b $CJ2 "${WS[@]}" $B/ws/u/term/$TID)" 403 "another session cannot attach without the password"
check "$(curl -s -b $CJ2 "${J[@]}" -H X-PCC:1 -d '{}' -w %{http_code} $B/api/u/term/$TID/claim)" '{"error":"confirm"}403' "taking it over asks for the password"
check "$(code -b $CJ2 -H X-PCC:1 -X DELETE $B/api/u/term/$TID)" 403 "another session cannot close it without the password"
check "$(code -b $CJ1 -H X-PCC:1 -X POST $B/api/auth/logout)" 200 "owner signs out"
sleep 2
check "$(curl -s -b $CJ2 $B/api/u/term | grep -c "\"id\":$TID,")" 0 "its terminal was closed at sign-out"
CJ=$CJ2; rm -f $CJ1 $CJ1.h

# brute force: the limiter answers 429 after repeated failures. Login alternates with the change-password form (a stolen session
# must not guess the password there): both count toward the same lock, so it comes after 6 failures in all. From loopback (the only
# client a local script can be): the PC's own browser waits 30 s after this; 20 failures in 10 min lock every untrusted client
# (not the devices that signed in recently), including the next runs of this script.
last=
for i in $(seq 1 12); do
  if [ $((i % 2)) = 1 ]; then last=$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"current":"sbagliata-di-proposito","password":"non-verra-mai-usata"}' $B/api/auth/password)
  else last=$(code "${J[@]}" -H X-PCC:1 -d '{"password":"sbagliata-di-proposito"}' $B/api/auth/login); fi
  [ "$last" = 429 ] && break
done
check "$([ "$last" = 429 ] && [ $i -le 7 ] && echo blocked)" blocked "brute force blocked, password-change failures included (429 after $i attempts)"
check "$(code "${J[@]}" -H X-PCC:1 -d '{"password":"sbagliata-di-proposito"}' $B/api/auth/login)" 429 "login refused while locked"
check "$(code -b $CJ "${J[@]}" -H X-PCC:1 -d '{"current":"x","password":"non-verra-mai-usata"}' $B/api/auth/password)" 429 "password change refused while locked"

# static files: hashed assets cached for good, the rest revalidated
A=$(curl -s $B/ | grep -o '/assets/index-[^"]*\.js' | head -1)
check "$(curl -s -o /dev/null -D - $B$A | tr -d '\r' | grep -i '^cache-control:' | cut -d' ' -f2-)" "public, max-age=31536000, immutable" "hashed asset cached as immutable ($A)"
check "$(curl -s -o /dev/null -D - $B/sw.js | tr -d '\r' | grep -i '^cache-control:' | cut -d' ' -f2-)" "no-cache" "service worker revalidated"

curl -s -o /dev/null -b $CJ -H X-PCC:1 -X POST $B/api/auth/logout
rm -f $CJ $CJ.h
[ $fail = 0 ] && echo "ALL OK" || echo "SOME FAILED"
