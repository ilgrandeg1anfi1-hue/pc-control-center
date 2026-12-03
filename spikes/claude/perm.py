# Spike: interactive permission approval over stdin/stdout stream-json (SDK control protocol).
import json, subprocess, sys
p = subprocess.Popen(["claude","-p","--model","haiku","--input-format","stream-json","--output-format","stream-json",
    "--verbose","--permission-prompt-tool","stdio"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8", shell=True)
def send(o): p.stdin.write(json.dumps(o)+"\n"); p.stdin.flush()
send({"type":"user","message":{"role":"user","content":"Crea c.txt con scritto 'ok'. Rispondi in una riga."}})
for line in p.stdout:
    o = json.loads(line); t = o.get("type")
    if t == "control_request":
        print("CONTROL_REQUEST", json.dumps(o, ensure_ascii=False)[:500])
        r = o["request"]
        send({"type":"control_response","response":{"subtype":"success","request_id":o["request_id"],
              "response":{"behavior":"allow","updatedInput":r.get("input",{})}}})
    elif t in ("assistant","result") or (t=="system" and o.get("subtype") in ("init","permission_denied")):
        print(t, o.get("subtype"), json.dumps(o, ensure_ascii=False)[:200])
    if t == "result":
        p.stdin.close(); break
p.wait(timeout=30); print("exit", p.returncode)
