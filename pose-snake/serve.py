#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
本地演示服务器
------------------------------------------------------------
比 `python -m http.server` 多做三件事，都是为了少踩坑：

1. 常见错误路径自动重定向回首页
   比如把地址写成 /pose-snake/ 或 /index.html/ 也不会看到 404
2. 真 404 时返回一个带正确链接的提示页，而不是干巴巴的 Error response
3. 端口已被占用时不再报错退出，而是直接打开浏览器

用法：python serve.py [端口]
      python serve.py 8123 --lan          # 监听 0.0.0.0，给手机 / 平板用
      python serve.py 8123 --lan --ssl    # 同上，但走 HTTPS（手机要开摄像头必须用它）
"""
import gzip
import http.server
import socketserver
import socket
import ssl
import sys
import threading
import webbrowser
from pathlib import Path

ROOT = Path(__file__).resolve().parent
DEFAULT_PORT = 8123
# 自签证书的位置（--ssl 时读取；不存在就现生成，见 ensure_cert）
CERT_DIR = ROOT / 'certs'
CERT_FILE = CERT_DIR / 'cert.pem'
KEY_FILE = CERT_DIR / 'key.pem'

# 这些路径都是"用户以为游戏在这儿"的高频误输入，统一送回首页
REDIRECT_PATHS = {
    '/pose-snake',
    '/pose-snake/',
    '/pose-snake/index.html',
    '/index',
    '/index.html/',
    '/game',
    '/game/',
    '/demo',
    '/demo/',
}

NOT_FOUND_PAGE = """<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<title>地址不对 · Pose Snake</title>
<style>
  html,body{{height:100%;margin:0;background:#0A0514;color:#E8DFFF;
    font-family:"PingFang SC","Microsoft YaHei",system-ui,sans-serif;
    display:grid;place-items:center;text-align:center;padding:24px}}
  .box{{max-width:600px}}
  h1{{font-size:26px;margin:0 0 14px;
     background:linear-gradient(100deg,#B6FF57,#5BEFA0 50%,#35D6E0);
     -webkit-background-clip:text;background-clip:text;color:transparent}}
  p{{font-size:14px;line-height:1.8;color:rgba(220,210,255,.75);margin:0 0 10px}}
  code{{background:rgba(255,255,255,.07);padding:2px 7px;border-radius:5px;
    font-size:13px;color:#B6FF57;word-break:break-all}}
  .tip{{margin:18px auto;padding:14px 18px;max-width:520px;text-align:left;
    border-radius:12px;background:rgba(255,197,61,.09);
    border:1px solid rgba(255,197,61,.28);font-size:13px;line-height:1.75;
    color:rgba(255,220,150,.92)}}
  a.btn{{display:inline-block;margin-top:22px;padding:14px 34px;border-radius:14px;
    font-weight:800;font-size:15px;color:#0A1F10;text-decoration:none;
    background:linear-gradient(180deg,#D4FF7A,#86F06A 60%,#4FD98A);
    box-shadow:0 10px 30px rgba(110,240,130,.3)}}
</style>
</head>
<body>
  <div class="box">
    <h1>这个地址没有页面</h1>
    <p>收到的路径是：</p>
    <p><code>{path}</code></p>
    {tip}
    <p>游戏在服务器根目录，正确地址只有这一段：</p>
    <p><code>http://127.0.0.1:{port}/</code></p>
    <a class="btn" href="/">点这里打开游戏</a>
  </div>
</body>
</html>
"""

# 路径里混进中文/强调符号，几乎都是"复制时把说明文字一起带上了"
DIRTY_PATH_TIP = """<div class="tip">
  <b>看起来地址里混入了说明文字。</b><br>
  常见原因是复制时把网址后面的内容一起选中了。
  请在地址栏里清空，只输入 <b>http://127.0.0.1:{port}/</b> 这一段，
  不要带星号、中文或空格。
</div>"""



class Handler(http.server.SimpleHTTPRequestHandler):
    """带友好错误页、路径纠正和本地模型包支持的静态服务器"""

    # MediaPipe 的 JS/WASM/模型都放在 vendor/ 下。
    # 显式声明 MIME：.mjs 若被当成 application/octet-stream，ES module 的 import() 会被浏览器拒绝；
    # .wasm 若类型不对， instantiateStreaming 会失败；不同 Python 版本的默认表并不一致。
    extensions_map = {
        **http.server.SimpleHTTPRequestHandler.extensions_map,
        '.mjs': 'text/javascript',
        '.js': 'text/javascript',
        '.wasm': 'application/wasm',
        '.task': 'application/octet-stream',
        '.data': 'application/octet-stream',
    }

    # 会被 gzip 的扩展名。.task 虽然是 zip 容器，实测 5.5MB→4.7MB（省 0.8MB），
    # 手机走隧道时这点差别也要省，且只压一次、之后走缓存。
    GZIP_EXTS = {'.js', '.mjs', '.wasm', '.html', '.css', '.json', '.svg', '.task'}
    # 压缩结果缓存：wasm 有 9MB，每次请求都现压要 0.5 秒以上，手机走隧道会明显卡
    _gzip_cache = {}
    _gzip_lock = threading.Lock()

    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=str(ROOT), **kwargs)

    def end_headers(self):
        # 本地资源约 25MB 且内容固定，允许长期缓存，重试时不必再传一遍
        if self.path.split('?', 1)[0].startswith('/vendor/'):
            self.send_header('Cache-Control', 'public, max-age=604800, immutable')
            # 编辑器内置预览（1729 等别的端口）拿不到 vendor 时，
            # 允许页面直接从本服务器跨域取同一套本地模型，仍然不需要外网
            self.send_header('Access-Control-Allow-Origin', '*')
        else:
            # 开发中的页面 / 脚本 / 样式必须每次回源校验：
            # 只发 Last-Modified 时浏览器会按启发式规则缓存住旧 JS，
            # 改完刷新看到的还是老代码（结算列宽那次就踩了这个坑）。
            self.send_header('Cache-Control', 'no-cache, must-revalidate')
        super().end_headers()

    def _send_gzip(self, file_path: Path) -> bool:
        """能压就压着发；返回 False 表示这个请求交给默认流程处理。

        手机通过隧道访问时带宽只有几百 KB/s，wasm 9MB 原样传要半分钟以上，
        压完 2~3MB 就能少等一半时间。压缩结果按 (路径, mtime) 缓存，改文件自动失效。
        """
        if 'gzip' not in (self.headers.get('Accept-Encoding') or '').lower():
            return False
        # Range 请求（视频拖动之类）不能整包压，交给默认实现
        if self.headers.get('Range'):
            return False
        if file_path.suffix.lower() not in self.GZIP_EXTS:
            return False
        try:
            st = file_path.stat()
        except OSError:
            return False
        if st.st_size < 1024:      # 太小，压了反而多几个字节头
            return False

        key = (str(file_path), st.st_mtime_ns)
        with self._gzip_lock:
            body = self._gzip_cache.get(key)
        if body is None:
            try:
                raw = file_path.read_bytes()
            except OSError:
                return False
            # mtime=0：输出稳定，同样的内容每次压出来的字节一致，便于缓存校验
            body = gzip.compress(raw, compresslevel=6, mtime=0)
            if len(body) >= len(raw):   # 压不动（已经是压缩格式）就别装了
                return False
            with self._gzip_lock:
                self._gzip_cache[key] = body

        self.send_response(200)
        self.send_header('Content-Type', self.guess_type(str(file_path)))
        self.send_header('Content-Encoding', 'gzip')
        self.send_header('Content-Length', str(len(body)))
        self.send_header('Vary', 'Accept-Encoding')
        self.end_headers()
        if self.command != 'HEAD':
            self.wfile.write(body)
        return True

    def _resolve_file(self, raw_path: str):
        """把 URL 路径映射到磁盘文件；目录 / 越界 / 不存在一律返回 None。"""
        rel = raw_path.lstrip('/') or 'index.html'
        try:
            fp = (ROOT / rel).resolve()
            fp.relative_to(ROOT)          # 防 ../
        except (ValueError, OSError):
            return None
        return fp if fp.is_file() else None

    def _handle(self):
        raw_path = self.path.split('?', 1)[0]

        # 1) 常见误输入 → 重定向回首页
        if raw_path in REDIRECT_PATHS:
            self.send_response(302)
            self.send_header('Location', '/')
            self.end_headers()
            return

        # 2) 能 zip 就先 zip；压不了或压不动再走默认静态文件流程
        fp = self._resolve_file(raw_path)
        if fp is not None and self._send_gzip(fp):
            return
        super().do_GET()

    def do_GET(self):
        self._handle()

    def do_HEAD(self):
        # HEAD 也走同一套：头部该有的 Content-Encoding / Content-Length 要和 GET 一致
        self._handle()


    def send_error(self, code, message=None, explain=None):
        # 只美化 404，其他错误保持原样
        if code != 404:
            return super().send_error(code, message, explain)

        port = self.server.server_address[1]
        # 路径里带非 ASCII、星号或空格 → 基本可以断定是复制时把说明文字带上了
        dirty = any(ord(ch) > 127 for ch in self.path) or '*' in self.path
        tip = DIRTY_PATH_TIP.format(port=port) if dirty else ''

        body = NOT_FOUND_PAGE.format(path=self.path, port=port, tip=tip).encode('utf-8')

        self.send_response(404)
        self.send_header('Content-Type', 'text/html; charset=utf-8')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        # 浏览器会用页面内容渲染，而不是显示裸的 Error response
        self.wfile.write(body)

    def log_message(self, fmt, *args):
        # 只打印非 200 的请求，控制台干净一些
        status = args[1] if len(args) > 1 else ''
        if status and not str(status).startswith('2'):
            sys.stderr.write(f'  [{status}] {args[0]}\n')


class Server(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


def lan_ips():
    """列出本机可被手机访问的 IPv4，默认出口地址排第一。

    不真的发包：UDP connect 只会让系统选一条路由，不会产生流量。
    """
    found = []
    try:
        s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            s.connect(('8.8.8.8', 80))
            found.append(s.getsockname()[0])
        finally:
            s.close()
    except OSError:
        pass
    try:
        for info in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
            ip = info[4][0]
            if ip not in found:
                found.append(ip)
    except OSError:
        pass
    # 回环和 APIPA 对手机完全没用，剔掉
    return [ip for ip in found if not ip.startswith('127.') and not ip.startswith('169.254.')]


def ensure_cert(ips):
    """准备自签证书；返回 (cert, key)，失败返回 None。

    手机浏览器只在「安全上下文」里给摄像头：http://192.168.x.x 会被直接拒绝，
    所以局域网访问必须走 HTTPS。自签证书手机第一次会警告，点「继续前往」即可。
    """
    if CERT_FILE.exists() and KEY_FILE.exists():
        return CERT_FILE, KEY_FILE

    import shutil
    import subprocess

    exe = shutil.which('openssl')
    if not exe:
        # Git for Windows 自带 openssl，但通常不在系统 PATH 里
        for guess in (r'C:\Program Files\Git\usr\bin\openssl.exe',
                      r'C:\Program Files\Git\mingw64\bin\openssl.exe'):
            if Path(guess).exists():
                exe = guess
                break
    if not exe:
        print('[serve] 找不到 openssl，无法生成自签证书。')
        print('       请手动生成后放到 certs/：')
        print(f'         openssl req -x509 -newkey rsa:2048 -nodes -days 825 \\')
        print(f'           -keyout {KEY_FILE.name} -out {CERT_FILE.name} \\')
        print(f'           -subj "/CN=pose-snake" -addext "subjectAltName=IP:127.0.0.1,IP:{ips[0] if ips else "192.168.1.2"}"')
        return None

    CERT_DIR.mkdir(exist_ok=True)
    san = ','.join(['DNS:localhost', 'IP:127.0.0.1'] + [f'IP:{ip}' for ip in ips])
    cmd = [
        exe, 'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '825',
        '-keyout', str(KEY_FILE), '-out', str(CERT_FILE),
        '-subj', '/CN=pose-snake', '-addext', f'subjectAltName={san}',
    ]
    try:
        subprocess.run(cmd, check=True, capture_output=True)
    except (subprocess.CalledProcessError, OSError) as e:
        print(f'[serve] 生成证书失败：{e}')
        return None
    print(f'[serve] 已生成自签证书：{CERT_FILE.relative_to(ROOT)}（含 {san}）')
    return CERT_FILE, KEY_FILE


def already_running(port: int) -> bool:
    """端口上已经有服务在响应，说明之前起过"""
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.settimeout(0.6)
        return s.connect_ex(('127.0.0.1', port)) == 0


def main() -> int:
    port = DEFAULT_PORT
    # --no-browser：只起服务、不开窗口。
    # 自动化自检（tools/chrome-check.mjs）自己决定用哪个浏览器、开哪个 profile，
    # 避免这里额外弹一个默认浏览器窗口。
    no_browser = False
    lan = False        # 监听 0.0.0.0，让手机 / 平板能连
    use_ssl = False    # 走 HTTPS（手机开摄像头的前提）
    for arg in sys.argv[1:]:
        if arg in ('--no-browser', '-n'):
            no_browser = True
            continue
        if arg in ('--lan', '--host'):
            lan = True
            continue
        if arg in ('--ssl', '--https'):
            use_ssl = True
            continue
        try:
            port = int(arg)
        except ValueError:
            print(f'[serve] 端口参数无效：{arg}')
            return 2

    scheme = 'https' if use_ssl else 'http'
    url = f'{scheme}://127.0.0.1:{port}/'
    host = '0.0.0.0' if lan else '127.0.0.1'

    # 已经有服务在跑：直接开浏览器，不必再起一个。
    # --lan 例外：老服务可能只绑了 127.0.0.1，手机连不进来，必须独占端口重起。
    if already_running(port):
        if lan:
            print(f'[serve] 端口 {port} 已被另一个服务占用（多半是只绑了 127.0.0.1 的那个），')
            print(f'        手机连不进来。请先关闭它，或换个端口：python serve.py {port + 1} --lan --ssl')
            return 1
        if no_browser:
            print(f'[serve] 端口 {port} 已有服务在运行，复用')
        else:
            print(f'[serve] 端口 {port} 已有服务在运行，直接打开 {url}')
            webbrowser.open(url)
        return 0

    if not (ROOT / 'index.html').exists():
        print(f'[serve] 错误：{ROOT} 下找不到 index.html')
        return 1

    ips = lan_ips() if lan else []

    # HTTPS：证书不到位就别假装能跑，手机开不了摄像头等于白搭
    ctx = None
    if use_ssl:
        pair = ensure_cert(ips)
        if not pair:
            return 1
        ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        ctx.load_cert_chain(certfile=str(pair[0]), keyfile=str(pair[1]))

    try:
        httpd = Server((host, port), Handler)
    except OSError as e:
        print(f'[serve] 无法监听 {host}:{port}：{e}')
        return 1
    if ctx:
        httpd.socket = ctx.wrap_socket(httpd.socket, server_side=True)

    # 启动时把资源状态说清楚：本地包在就完全不依赖外网
    local_model = ROOT / 'vendor' / 'mediapipe' / 'pose_landmarker_lite.task'
    model_state = '本地包已就位 · 无需外网' if local_model.exists() else '本地包缺失 · 将尝试在线 CDN'

    print('=' * 52)
    print('  Pose Snake · 体感贪吃蛇')
    print(f'  本机：{url}')
    if lan:
        print(f'  监听：{host}:{port}（局域网可访问）')
        for ip in ips:
            print(f'  手机：{scheme}://{ip}:{port}/')
        if use_ssl:
            print('  ⚠ 自签证书：手机上会提示"不安全"，点「高级 → 继续前往」即可；')
            print('    只有点过去之后浏览器才允许开摄像头。')
        else:
            print('  ⚠ 没加 --ssl：手机浏览器会拒绝开摄像头（安全上下文限制）。')
            print('    要玩体感请用：python serve.py %d --lan --ssl' % port)
    print(f'  姿态模型：{model_state}')
    print('  首次打开请允许摄像头权限')
    print('  关闭本窗口即停止服务')
    print('=' * 52)

    # 稍等一下再开浏览器，确保服务已经在监听
    if not no_browser:
        threading.Timer(0.6, lambda: webbrowser.open(url)).start()

    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        print('\n[serve] 已停止')
    finally:
        httpd.server_close()
    return 0


if __name__ == '__main__':
    sys.exit(main())
