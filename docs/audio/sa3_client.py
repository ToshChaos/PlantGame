"""Minimal stdio MCP client for audio-studio-mcp (https://github.com/kanaworksai-hue/audio-studio-mcp).

Sessions that have the `mcp__audio-studio__*` tools can call them directly; this client runs the same server from a
plain shell so the music scripts (make_music_sa3.py) are reproducible outside a Claude session.
Server install: ~/Projects/AudioStudio (runtime, Hugging Face cache, outputs); see docs/pipeline.md "Music".
"""
import json, os, subprocess

STUDIO = os.path.expanduser("~/Projects/AudioStudio")
ENV = {
    "HF_HUB_CACHE": os.path.join(STUDIO, "hf-cache"),
    "AUDIO_STUDIO_HOME": os.path.join(STUDIO, "runtime"),
    "AUDIO_STUDIO_OUTPUT_DIR": os.path.join(STUDIO, "outputs"),
    "AUDIO_STUDIO_FFMPEG": "/opt/homebrew/bin/ffmpeg",
}
CMD = ["/opt/homebrew/bin/uvx", "--python", "3.11", "audio-studio-mcp"]


class Studio:
    def __init__(self):
        self.p = subprocess.Popen(CMD, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                                  env=dict(os.environ, **ENV), text=True)
        self._id = 0
        self._rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                 "clientInfo": {"name": "overgrown-music", "version": "1"}})
        self._send({"jsonrpc": "2.0", "method": "notifications/initialized"})

    def _send(self, m):
        self.p.stdin.write(json.dumps(m) + "\n"); self.p.stdin.flush()

    def _rpc(self, method, params):
        self._id += 1; self._send({"jsonrpc": "2.0", "id": self._id, "method": method, "params": params})
        while True:
            line = self.p.stdout.readline()
            if not line: raise RuntimeError("audio-studio-mcp exited")
            m = json.loads(line)
            if m.get("id") == self._id:
                if "error" in m: raise RuntimeError(m["error"])
                return m["result"]

    def call(self, tool, **args):
        r = self._rpc("tools/call", {"name": tool, "arguments": args})
        if r.get("isError"): raise RuntimeError(r["content"])
        if r.get("structuredContent") is not None: return r["structuredContent"]
        return "\n".join(c.get("text", "") for c in r["content"])

    def close(self):
        try: self.call("unload_models")
        finally: self.p.terminate()
