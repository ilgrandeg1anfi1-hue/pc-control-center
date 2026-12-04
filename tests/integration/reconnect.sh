#!/bin/bash
# Remote desktop reconnection check: 20 short sessions in a row must all get frames from the hardware encoder.
# Before the fix each session leaked an NVENC session and from the 12th on the stream fell back to a software path that sent nothing.
# Usage (Git Bash, dev server running): source tests/dev.sh; bash tests/integration/reconnect.sh
source "$(dirname "$0")/../dev.sh"
C=$(grep pcc_session $CJ | awk '{print $7}')
fail=0
for i in $(seq 1 20); do
  r=$(timeout 20 node "$(dirname "$0")/stream.mjs" $B "$C" 1 2>&1)
  echo "$r" | grep -q '"hardware":true' && ! echo "$r" | grep -q '"video":0' || { echo "FAIL session $i: $(echo "$r" | grep -o '"encoder":"[^"]*","hardware":[a-z]*\|"video":[0-9]*' | tr '\n' ' ')"; fail=1; }
done
r=$(timeout 20 node "$(dirname "$0")/stream.mjs" $B "$C" 2 '{"hw":false}' 2>&1)
echo "$r" | grep -q '"video":0' && { echo "FAIL software encoder sent no frames"; fail=1; }
[ $fail = 0 ] && echo "ALL OK (20 hardware sessions, software encoder sends frames)"
exit $fail
