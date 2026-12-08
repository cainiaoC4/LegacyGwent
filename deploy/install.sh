#!/usr/bin/env bash
# Debian 私服安装 / 升级：只从 GitHub Release 拉清单，程序本体由 Docker 从 GHCR 拉。
# 用法: sudo bash install.sh [latest|vX.Y.Z]
set -euo pipefail

REPO="${GWENT_REPO:-cainiaoC4/LegacyGwent}"
VERSION="${1:-latest}"
DEPLOY_DIR="${GWENT_DEPLOY_DIR:-$PWD/gwent}"

if [ "$VERSION" = "latest" ]; then
  BASE="https://github.com/$REPO/releases/latest/download"
else
  BASE="https://github.com/$REPO/releases/download/$VERSION"
fi

command -v docker >/dev/null 2>&1 || { echo "先装 docker.io + docker-compose-plugin"; exit 1; }
docker compose version >/dev/null 2>&1 || { echo "需要 Docker Compose v2"; exit 1; }

mkdir -p "$DEPLOY_DIR"
curl -fsSL -o "$DEPLOY_DIR/docker-compose.yml"  "$BASE/docker-compose.yml"
curl -fsSL -o "$DEPLOY_DIR/server.ini.example" "$BASE/server.ini.example"
curl -fsSL -o "$DEPLOY_DIR/SHA256SUMS"         "$BASE/SHA256SUMS"
(cd "$DEPLOY_DIR" && sha256sum -c SHA256SUMS)

cd "$DEPLOY_DIR"
docker compose pull
docker compose up -d

# diy 线没有 /healthz，用 GET / 探活（200 即 Blazor 首页可服务）
ok=false
for _ in $(seq 1 30); do
  if curl -fsS --max-time 2 http://127.0.0.1:5005/ >/dev/null 2>&1; then ok=true; break; fi
  sleep 2
done
[ "$ok" = true ] || { echo "启动失败，看 docker compose logs --tail=200 server"; exit 2; }

docker compose ps
echo "OK: 服务端在 5005；客户端填 http://<Debian 域名或公网IP>:5005"
echo "防火墙/安全组只放行 TCP 5005。升级：bash install.sh <新tag>，回滚：bash install.sh <旧tag>"
