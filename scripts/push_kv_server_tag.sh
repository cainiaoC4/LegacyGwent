#!/usr/bin/env bash
# 在 Kv-premium 上打 kv-* tag 并推送，触发 .github/workflows/server-release.yml。
# CI 做三件事：docker build + push ghcr.io/<repo>:<tag> 和 :stable、
# 生成锁定镜像 tag 的 dist/docker-compose.yml + SHA256SUMS、挂到同名 GitHub Release。
# 之后在 Debian/CT 上：bash install.sh <tag>  （deploy/install.sh 必须有显式 kv-* tag）
#
# 用法:
#   bash scripts/push_kv_server_tag.sh                 # 默认 kv-2.2.1（deploy/README.md:60 的示例）
#   bash scripts/push_kv_server_tag.sh kv-2.2.2
#   bash scripts/push_kv_server_tag.sh kv-2.2.2 --wait  # 额外轮询 CI 直到完成并列出 Release 资产
set -euo pipefail

REPO_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$REPO_DIR"
REMOTE="${GWENT_REMOTE:-origin}"
BRANCH="Kv-premium"
GH_REPO="${GWENT_GH_REPO:-cainiaoC4/LegacyGwent}"
TAG="${1:-kv-2.2.1}"
WAIT=0
[ "${2:-}" = "--wait" ] && WAIT=1
STARTED="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

die() { echo "ERROR: $*" >&2; exit 1; }

[[ "$TAG" == kv-* ]] || die "tag 必须以 kv- 开头（server-release.yml:7 的 push.tags 匹配 kv-*）"
[[ "$TAG" =~ ^kv-[A-Za-z0-9._-]+$ ]] || die "tag 含非法字符: $TAG"

# 1) tag 必须打在含 Kv-premium 版 server-release.yml 的 commit 上，否则 checkout 到的是别的 workflow
[ "$(git branch --show-current)" = "$BRANCH" ] || die "当前分支不是 $BRANCH"
# 只看已跟踪文件：本脚本自身可以是未跟踪的新文件，不影响打 tag
[ -z "$(git status --porcelain --untracked-files=no)" ] || die "已跟踪文件有未提交改动，先提交或 stash"
git cat-file -e "HEAD:.github/workflows/server-release.yml" || die "HEAD 缺少 .github/workflows/server-release.yml"
grep -q 'kv-\*' ".github/workflows/server-release.yml" || die "server-release.yml 不是 kv-* 版本"

git fetch "$REMOTE" --tags --quiet
LOCAL_SHA="$(git rev-parse HEAD)"
REMOTE_SHA="$(git rev-parse "$REMOTE/$BRANCH")"
[ "$LOCAL_SHA" = "$REMOTE_SHA" ] || die "本地 HEAD($LOCAL_SHA) 与 $REMOTE/$BRANCH($REMOTE_SHA) 不一致，先 push 分支"

# 2) 不允许覆盖已有 tag / Release
if git rev-parse -q --verify "refs/tags/$TAG" >/dev/null; then die "本地已存在 tag $TAG"; fi
if git ls-remote --tags "$REMOTE" "refs/tags/$TAG" | grep -q .; then die "远端已存在 tag $TAG"; fi

echo "分支   : $BRANCH @ ${LOCAL_SHA:0:8}"
echo "tag    : $TAG"
echo "镜像   : ghcr.io/${GH_REPO,,}:$TAG  (+ :stable)"
echo "注意   : server-release.yml:49 会把 :stable 一并指向本次镜像；现有私服若用 :stable 会被升级。"
echo "         install.sh 用显式 tag，不受影响；但别用 releases/latest/download。"

# 3) 只推 tag，不推分支；tag push 触发 server-image-release，release.yml 的 v* 不匹配
git tag -a "$TAG" -m "server image release $TAG"
git push "$REMOTE" "refs/tags/$TAG"

echo
echo "已推送。CI: https://github.com/$GH_REPO/actions/workflows/server-release.yml"
echo "完成后在 Debian/CT 上: bash install.sh $TAG"
echo "客户端: 地址随包写在 Assets/StreamingAssets/server.ini（Host/Port/Scheme），玩家零配置"

# 4) 可选：用本机 git 凭据轮询 Actions + Release 资产（不写死任何 token）
if [ "$WAIT" -eq 0 ]; then exit 0; fi

TOKEN="$(GIT_TERMINAL_PROMPT=0 git credential fill <<EOF | sed -n 's/^password=//p'
protocol=https
host=github.com

EOF
)"
[ -n "$TOKEN" ] || die "拿不到 github.com 凭据，跳过轮询（tag 已推送，可去 Actions 页面看）"
api() { curl -sS -H "Authorization: Bearer $TOKEN" -H "Accept: application/vnd.github+json" "$1"; }

echo
echo "等待 CI ..."
for _ in $(seq 1 60); do
  STATE="$(api "https://api.github.com/repos/$GH_REPO/actions/workflows/server-release.yml/runs?per_page=10" \
    | python -c "
import sys, json
d = json.load(sys.stdin)
sha, since = sys.argv[1], sys.argv[2]
rs = [r for r in d.get('workflow_runs', []) if r['head_sha'] == sha and r['event'] == 'push' and r['created_at'] >= since]
if not rs:
    print('WAITING')
else:
    r = rs[0]
    print(r['status'], r['conclusion'], r['id'], r['html_url'])
" "$LOCAL_SHA" "$STARTED")"
  echo "  $STATE"
  case "$STATE" in
    completed*) break ;;
  esac
  sleep 20
done

case "$STATE" in
  "completed success"*) ;;
  *) die "CI 未成功完成，去 Actions 页面看日志" ;;
esac

echo "Release 资产:"
api "https://api.github.com/repos/$GH_REPO/releases/tags/$TAG" \
  | python -c "
import sys, json
d = json.load(sys.stdin)
print(' ', d.get('tag_name'), [a['name'] for a in d.get('assets', [])])
"
echo "OK. 现在可以在 Debian/CT 上跑: bash install.sh $TAG"
