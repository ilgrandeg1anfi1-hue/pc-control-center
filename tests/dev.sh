#!/bin/bash
# Dev helpers: start/stop the dev server (pcc run) on port $PCC_PORT (default 47199) with a throwaway data dir, logged in as $CJ.
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
S=$(cygpath -u "${PCC_DEV_DIR:-$TEMP/pcc-dev}"); mkdir -p $S
P=${PCC_PORT:-47199}; B=http://127.0.0.1:$P; CJ=$S/dev.cookies
stop() { pwsh -NoProfile -c "Get-Process pcc -ErrorAction SilentlyContinue | Where-Object { \$_.Path -like '*\bin\Debug\*' } | Stop-Process -Force"; }
start() {
  stop; sleep 1
  local D=$S/devdata; [ "$1" = fresh ] && rm -rf $D
  (cd "$ROOT" && src/Pcc/bin/Debug/net10.0-windows10.0.19041.0/win-x64/pcc.exe run --data "$(cygpath -w $D)" --port $P --web src/Pcc/wwwroot > $S/dev.log 2>&1 &)
  for i in $(seq 1 30); do curl -s $B/api/auth/state >/dev/null && break; sleep 0.5; done
  if [ -f $D/setup-code.txt ]; then
    curl -s -c $CJ -o /dev/null -H Content-Type:application/json -H X-PCC:1 -d "{\"code\":\"$(cat $D/setup-code.txt)\",\"password\":\"password-di-prova\"}" $B/api/auth/setup
  else
    curl -s -c $CJ -o /dev/null -H Content-Type:application/json -H X-PCC:1 -d '{"password":"password-di-prova"}' $B/api/auth/login
  fi
}
api() { curl -s -b $CJ -H Content-Type:application/json -H X-PCC:1 "$@"; }
