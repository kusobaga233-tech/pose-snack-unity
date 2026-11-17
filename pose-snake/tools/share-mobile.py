#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
手机分享：一条命令把游戏推到公网，输出二维码
------------------------------------------------------------
为什么不直接用局域网 IP：手机浏览器只在安全上下文里给摄像头，必须 HTTPS；
而这台机器的网络被标成「公用」，防火墙对 python 有入站 Block，
手机走局域网会被拦。公网隧道走的是出站连接，不受影响。

用法：python tools/share-mobile.py
      python tools/share-mobile.py --port=8124
      python tools/share-mobile.py --lan      # 只起局域网 HTTPS，不开隧道

按 Ctrl+C 结束隧道。
"""
import os
import re
import socket
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BIN = ROOT / 'tools' / 'bin' / 'cloudflared.exe'
CF_URL = 'https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe'


def port_open(port: int) -> bool:
    """端口上有服务在听吗（裸 TCP，不经代理）"""
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.settimeout(0.6)
        return s.connect_ex(('127.0.0.1', port)) == 0


def ensure_server(port: int) -> subprocess.Popen | None:
    """本地 HTTP 服务没起就拉一个（隧道转发到它）"""
    if port_open(port):
        print(f'[share] 复用已在运行的本地服务 :{port}')
        return None
    print(f'[share] 启动本地服务 :{port}')
    p = subprocess.Popen([sys.executable, '-u', 'serve.py', str(port), '--lan', '--no-browser'],
                         cwd=str(ROOT), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for _ in range(30):
        if port_open(port):
            return p
        time.sleep(0.2)
    raise RuntimeError(f'本地服务没起来（端口 {port}）')


def ensure_cloudflared() -> Path:
    """cloudflared 不在就下一份（免安装、不需要管理员）"""
    if BIN.exists():
        return BIN
    BIN.parent.mkdir(parents=True, exist_ok=True)
    print('[share] 首次运行，正在下载 cloudflared（约 53MB）…')
    subprocess.run(['curl', '-sL', '--max-time', '300', '-o', str(BIN), CF_URL], check=True)
    if not BIN.exists() or BIN.stat().st_size < 1024 * 1024:
        raise RuntimeError('cloudflared 下载失败，可手动下载后放到 tools/bin/')
    return BIN


def make_qr(url: str) -> Path | None:
    """有 segno 就顺手生成二维码，没有也不影响"""
    try:
        import segno
    except ImportError:
        print('[share] 没装 segno，跳过二维码（pip install segno 可启用）')
        return None
    out = ROOT / 'screenshots' / 'qr-share.png'
    out.parent.mkdir(exist_ok=True)
    segno.make(url, error='m').save(str(out), scale=11, border=3, dark='#0a1f10', light='#c8ff8a')
    return out


def lan_ip() -> str:
    """默认出口 IP（UDP connect 只选路，不发包）"""
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
            s.connect(('8.8.8.8', 80))
            return s.getsockname()[0]
    except OSError:
        return ''


def main() -> int:
    port = 8124
    lan_only = False
    for arg in sys.argv[1:]:
        if arg.startswith('--port='):
            port = int(arg.split('=', 1)[1])
        elif arg in ('--lan', '--lan-only'):
            lan_only = True

    server = ensure_server(port)

    if lan_only:
        print(f'\n[share] 局域网 HTTPS 已在 :{port}（需要另起 python serve.py {port} --lan --ssl）')
        print(f'        手机访问：https://{lan_ip()}:8443/')
        return 0

    exe = ensure_cloudflared()
    print('[share] 建立公网隧道…')
    proc = subprocess.Popen([str(exe), 'tunnel', '--url', f'http://127.0.0.1:{port}', '--no-autoupdate'],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, encoding='utf-8', errors='replace', bufsize=1)

    url = None
    deadline = time.time() + 60
    try:
        for line in proc.stdout:
            m = re.search(r'https://[a-z0-9-]+\.trycloudflare\.com', line or '')
            if m and not url:
                url = m.group(0)
                qr = make_qr(url)
                print('\n' + '=' * 56)
                print('  手机打开这个地址（扫码或手输）')
                print(f'  {url}')
                if qr:
                    print(f'  二维码：{qr.relative_to(ROOT)}')
                print(f'  局域网备选：https://{lan_ip()}:8443/（自签证书，需放行防火墙）')
                print('  首次加载约 20 秒（模型 11MB，之后走浏览器缓存秒开）')
                print('  Ctrl+C 结束')
                print('=' * 56 + '\n')
                break
            if time.time() > deadline:
                break
        # 把隧道日志继续回显（出错时能看见）
        for line in proc.stdout:
            if line.strip() and ('ERR' in line or 'WRN' in line):
                print('[tunnel]', line.strip())
    except KeyboardInterrupt:
        pass
    finally:
        proc.terminate()
        if server:
            server.terminate()
        print('[share] 已停止')
    return 0 if url else 1


if __name__ == '__main__':
    sys.exit(main())
