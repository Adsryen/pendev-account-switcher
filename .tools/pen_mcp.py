"""本地 Pen 官方 MCP 服务的最小 stdio 客户端。

用法（在本仓库根目录）：
  python .tools/pen_mcp.py tools
  python .tools/pen_mcp.py call <toolName> '<jsonArgs>'
  python .tools/pen_mcp.py script '<jsonArrayOfCalls>'

每次调用都会新起一个 mcp-server 进程，握手后执行，然后退出。
消息按 MCP stdio 规范一行一条 JSON（也兼容 Content-Length 头，读取时自动判断）。
"""
import json
import os
import subprocess
import sys
import threading
import time

EXE = os.path.join(
    os.environ["LOCALAPPDATA"],
    "Programs", "Pen", "resources", "app.asar.unpacked", "out", "mcp-server-windows-x64.exe",
)
ARGS = ["--app", "desktop", "-enable_spawn_agents", "-enable_open_canvas", "-enable_start_task"]


class Session:
    def __init__(self, timeout=120):
        self.timeout = timeout
        self.proc = subprocess.Popen(
            [EXE] + ARGS,
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            bufsize=0,
        )
        self._id = 0
        self._responses = {}
        self._lock = threading.Lock()
        self._buf = b""
        reader = threading.Thread(target=self._read_loop, daemon=True)
        reader.start()

    def _read_loop(self):
        stream = self.proc.stdout
        while True:
            chunk = stream.readline()
            if not chunk:
                return
            line = chunk.decode("utf-8", "replace").strip()
            if not line:
                continue
            if line.lower().startswith("content-length:"):
                # 兼容带头的实现：读空行后再读指定长度
                blank = stream.readline()
                length = int(line.split(":", 1)[1].strip())
                body = stream.read(length).decode("utf-8", "replace")
                self._dispatch(body)
                continue
            self._dispatch(line)

    def _dispatch(self, payload):
        try:
            msg = json.loads(payload)
        except Exception:
            return
        if "id" in msg:
            with self._lock:
                self._responses[msg["id"]] = msg

    def _send(self, payload):
        data = json.dumps(payload, ensure_ascii=False).encode("utf-8") + b"\n"
        self.proc.stdin.write(data)
        self.proc.stdin.flush()

    def request(self, method, params=None):
        self._id += 1
        rid = self._id
        self._send({"jsonrpc": "2.0", "id": rid, "method": method, "params": params or {}})
        deadline = time.time() + self.timeout
        while time.time() < deadline:
            with self._lock:
                if rid in self._responses:
                    return self._responses.pop(rid)
            time.sleep(0.05)
        raise TimeoutError(f"{method} 超时（{self.timeout}s）")

    def notify(self, method, params=None):
        self._send({"jsonrpc": "2.0", "method": method, "params": params or {}})

    def initialize(self):
        resp = self.request("initialize", {
            "protocolVersion": "2025-06-18",
            "capabilities": {},
            "clientInfo": {"name": "dsh-pen-client", "version": "0"},
        })
        self.notify("notifications/initialized")
        return resp

    def call(self, name, args):
        return self.request("tools/call", {"name": name, "arguments": args})

    def close(self):
        try:
            self.proc.stdin.close()
        except Exception:
            pass
        try:
            self.proc.terminate()
        except Exception:
            pass


def text_of(result):
    """把 tools/call 结果压成可读文本；图片落盘成 png，返回路径方便直接看。"""
    import base64
    shots = os.path.join(os.path.dirname(os.path.abspath(__file__)), "shots")
    os.makedirs(shots, exist_ok=True)
    parts = []
    index = 0
    for item in result.get("result", {}).get("content", []):
        if item.get("type") == "text":
            parts.append(item.get("text", ""))
        elif item.get("type") == "image":
            index += 1
            data = base64.b64decode(item.get("data", ""))
            name = f"shot-{time.strftime('%H%M%S')}-{index}.png"
            path = os.path.join(shots, name)
            with open(path, "wb") as handle:
                handle.write(data)
            parts.append(f"[screenshot] {path}  ({len(data)} bytes)")
        else:
            parts.append(json.dumps(item, ensure_ascii=False)[:400])
    return "\n".join(parts)


def load_args(raw):
    """参数可以是内联 JSON，也可以是 @文件路径（PowerShell 传参容易被空格拆开）。"""
    if raw is None:
        return {}
    if raw.startswith("@"):
        with open(raw[1:], "r", encoding="utf-8-sig") as handle:
            return json.load(handle)
    return json.loads(raw)


def emit(text, limit=3000):
    """控制台是 GBK，统一按 UTF-8 输出并截断；完整内容落到 .tools/last-output.txt。"""
    try:
        with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "last-output.txt"), "w", encoding="utf-8") as handle:
            handle.write(text)
    except Exception:
        pass
    shown = text if len(text) <= limit else text[:limit] + f"...[已截断，全文见 .tools/last-output.txt，共 {len(text)} 字符]"
    sys.stdout.buffer.write((shown + "\n").encode("utf-8", "replace"))
    sys.stdout.buffer.flush()


def main(argv):
    if not os.path.exists(EXE):
        print("找不到 Pen MCP 程序：" + EXE)
        return 2
    session = Session()
    try:
        session.initialize()
        if argv[0] == "tools":
            resp = session.request("tools/list")
            tools = resp.get("result", {}).get("tools", [])
            for t in tools:
                print("-", t.get("name"), "·", (t.get("description") or "").split("\n")[0][:110])
            print("共", len(tools), "个工具")
            return 0
        if argv[0] == "call":
            name = argv[1]
            emit(text_of(session.call(name, load_args(argv[2] if len(argv) > 2 else None))))
            return 0
        if argv[0] == "script":
            calls = load_args(argv[1])
            for name, args in calls:
                print(f"== {name} {json.dumps(args, ensure_ascii=False)[:120]}")
                print(text_of(session.call(name, args)))
            return 0
        print("未知子命令")
        return 2
    finally:
        session.close()


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))