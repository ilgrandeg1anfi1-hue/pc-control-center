# Sourced by security.sh and service.sh: logs in to $B, cookie in $CJ, response headers in $CJ.h; prints the HTTP status.
# Password from $PCC_PASSWORD or a hidden prompt: never on the command line, where bash expands $ and ! and keeps it in history.
# pcc_password: asks once in the calling shell (pcc_login runs in $(...), a subshell that cannot keep it); not exported.
pcc_password() { [ -n "${PCC_PASSWORD-}" ] || { read -rsp 'Password di PC Control Center: ' PCC_PASSWORD </dev/tty; echo >&2; }; }
pcc_login() {
  local pw=${PCC_PASSWORD-} code= r
  [ -n "$pw" ] || { read -rsp 'Password di PC Control Center: ' pw </dev/tty; echo >&2; }
  pw=${pw//\\/\\\\}; pw=${pw//\"/\\\"} # JSON string escaping
  r=$(curl -s -c $CJ -D $CJ.h -H Content-Type:application/json -H X-PCC:1 -d "{\"password\":\"$pw\"}" -w '\n%{http_code}' $B/api/auth/login)
  if [[ $r == *'"totp":true'* ]]; then
    read -rp 'Codice della verifica in due passaggi: ' code </dev/tty
    r=$(curl -s -c $CJ -D $CJ.h -H Content-Type:application/json -H X-PCC:1 -d "{\"password\":\"$pw\",\"code\":\"${code//[^0-9A-Za-z-]/}\"}" -w '\n%{http_code}' $B/api/auth/login)
  fi
  echo "${r##*$'\n'}"
}
