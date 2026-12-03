# Spike: resume a session, then interrupt a running turn via control_request.
import json, subprocess, time, threading
p = subprocess.Popen(["claude","-p","--model","haiku","--resume","ed5ac2e0-12a8-42d3-99d3-4a312a456e87","--input-format","stream-json",
    "--output-format","stream-json","--verbose","--permission-prompt-tool","stdio"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8", shell=True)
def send(o): p.stdin.write(json.dumps(o)+"\n"); p.stdin.flush()
send({"type":"user","message":{"role":"user","content":"Che file hai creato prima? Solo il nome."}})
n = 0
for line in p.stdout:
    o = json.loads(line); t = o.get("type")
    if t == "assistant":
        for c in o["message"]["content"]:
            if c["type"] == "text": print("TEXT", c["text"][:120])
    if t in ("control_response",): print("CTRL_RESP", line[:200])
    if t == "result":
        n += 1; print("RESULT", n, o.get("subtype"), o.get("stop_reason"), o.get("is_error"))
        if n == 1:
            send({"type":"user","message":{"role":"user","content":"Scrivi una poesia lunghissima di 300 versi sul mare."}})
            threading.Timer(4, lambda: (send({"type":"control_request","request_id":"int-1","request":{"subtype":"interrupt"}}), print("SENT INTERRUPT", time.time()))).start()
        else:
            p.stdin.close(); break
p.wait(timeout=30); print("exit", p.returncode)
