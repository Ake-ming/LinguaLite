"""
给 LinguaLite 用的极简本地 OpenAI 兼容 mock 服务（仅用于性能基线测试）。

  GET  /v1/models             → 返回模型列表
  POST /v1/chat/completions   → 若 stream=true 按 SSE 逐块吐字，否则返回完整 JSON

不联网、不写盘、不需要第三方包。启动：python mock_api.py --port 18080
"""
import argparse
import json
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

MODELS = ["mock-translate-zh", "mock-translate-en", "mock-vision"]


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, fmt, *args):
        pass  # 静默，避免 console IO 影响 CPU 基线

    def _send_json(self, obj, status=200):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        path = self.path.split("?", 1)[0].rstrip("/")
        if path.endswith("/models"):
            self._send_json({"object": "list",
                             "data": [{"id": m, "object": "model"} for m in MODELS]})
            return
        # LM Studio 原生能力探测接口（可选）
        if path.endswith("/api/v0/models"):
            self._send_json({"data": [
                {"id": m, "type": "vlm" if "vision" in m else "llm"} for m in MODELS]})
            return
        self._send_json({"error": {"message": "not found"}}, 404)

    def do_POST(self):
        path = self.path.split("?", 1)[0].rstrip("/")
        length = int(self.headers.get("Content-Length", "0") or "0")
        raw = self.rfile.read(length) if length else b"{}"
        try:
            req = json.loads(raw)
        except Exception:
            req = {}
        if not path.endswith("/chat/completions"):
            self._send_json({"error": {"message": "not found"}}, 404)
            return

        translate = "这是一段由本地 mock 服务返回的译文，用来模拟流式输出。".strip()
        if not req.get("stream"):
            self._send_json({
                "id": "chatcmpl-mock", "object": "chat.completion",
                "choices": [{"index": 0, "message": {"role": "assistant", "content": translate},
                             "finish_reason": "stop"}],
            })
            return

        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream; charset=utf-8")
        self.send_header("Cache-Control", "no-cache")
        self.send_header("Connection", "keep-alive")
        self.end_headers()
        try:
            # 约 12 秒的连续输出，方便观察流式刷新期间的内存/CPU
            for i, ch in enumerate(translate):
                payload = {"id": "chatcmpl-mock", "object": "chat.completion.chunk",
                           "choices": [{"index": 0,
                                        "delta": {"content": ch},
                                        "finish_reason": None}]}
                self.wfile.write(("data: " + json.dumps(payload, ensure_ascii=False) + "\n\n").encode("utf-8"))
                self.wfile.flush()
                time.sleep(0.35)
            self.wfile.write(b"data: [DONE]\n\n")
            self.wfile.flush()
        except (BrokenPipeError, ConnectionResetError, OSError):
            pass

    def do_OPTIONS(self):
        self.send_response(204)
        self.end_headers()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=18080)
    args = ap.parse_args()
    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    server.daemon_threads = True
    print(f"mock api listening on 127.0.0.1:{args.port}", flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()
