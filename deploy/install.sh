#!/usr/bin/env bash
# Debian 私服安装 / 升级：只从 GitHub Release 拉清单，程序本体由 Docker 从 GHCR 拉。
# 用法: bash install.sh kv-<tag>   （必须显式指定 kv-* tag，不能用 latest）
set -euo pipefail

REPO="${GWENT_REPO:-cainiaoC4/LegacyGwent}"
VERSION="${1:-}"
DEPLOY_DIR="${GWENT_DEPLOY_DIR:-$PWD/gwent}"

if [ -z "$VERSION" ]; then
  echo "用法: bash install.sh kv-<tag>"
  echo "不要用 latest：tagged-release 也会创建 Release，releases/latest/download 可能指向官方客户端 Release。"
  exit 1
fi

BASE="https://github.com/$REPO/releases/download/$VERSION"

command -v docker >/dev/null 2>&1 || { echo "先装 docker-ce + docker-compose-plugin"; exit 1; }
docker compose version >/dev/null 2>&1 || { echo "需要 Docker Compose v2"; exit 1; }

mkdir -p "$DEPLOY_DIR"
curl -fsSL --connect-timeout 30 --max-time 120 --retry 5 --retry-all-errors --retry-delay 2 \
  -o "$DEPLOY_DIR/docker-compose.yml" "$BASE/docker-compose.yml"
curl -fsSL --connect-timeout 30 --max-time 120 --retry 5 --retry-all-errors --retry-delay 2 \
  -o "$DEPLOY_DIR/SHA256SUMS" "$BASE/SHA256SUMS"
(cd "$DEPLOY_DIR" && sha256sum -c SHA256SUMS)

cd "$DEPLOY_DIR"
docker compose pull
docker compose up -d

# 发布线 Startup.cs:117 有 MapHealthChecks("/healthz")
ok=false
for _ in $(seq 1 30); do
  if curl -fsS --max-time 2 http://127.0.0.1:5005/healthz >/dev/null 2>&1; then ok=true; break; fi
  sleep 2
done
[ "$ok" = true ] || { echo "启动失败，看 docker compose logs --tail=200 server"; exit 2; }

docker compose ps
echo "OK: 服务端在 5005；客户端地址随包写在 Assets/StreamingAssets/server.ini，玩家零配置"
echo "防火墙/安全组只放行 TCP 5005。升级：bash install.sh <新tag>，回滚：bash install.sh <旧tag>"
