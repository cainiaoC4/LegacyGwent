# 私服发布与部署（镜像型 / GitHub Release 清单）

参考 AFFiNE 自托管做法：**Release 只挂部署清单，程序本体是 GHCR 容器镜像**。
服务器不需要下载二进制或跑安装脚本切换软链，只拉清单再 `docker compose up -d`。

```mermaid
flowchart LR
  subgraph CI["GitHub Actions（push tag v*）"]
    direction TB
    A["checkout Kv"] --> B["docker build<br/>context: src/Cynthia.Card"]
    B --> C["push ghcr.io/...:vX.Y.Z<br/>+ :stable"]
    C --> D["生成锁定 tag 的<br/>docker-compose.yml + SHA256SUMS"]
    D --> E["softprops/action-gh-release<br/>挂到 Release 资产"]
  end
  subgraph HOST["Debian 私服"]
    direction TB
    F["curl releases/latest/download/<br/>docker-compose.yml"] --> G["docker compose pull && up -d"]
    G --> H["从 GHCR 拉镜像"]
  end
  E --> F
  C --> H
```

## 服务器命令

```bash
sudo apt install -y docker.io docker-compose-plugin curl
curl -fsSL -O https://github.com/cainiaoC4/LegacyGwent/releases/latest/download/docker-compose.yml
curl -fsSL -O https://github.com/cainiaoC4/LegacyGwent/releases/latest/download/server.ini.example
docker compose pull && docker compose up -d
curl -fsS http://127.0.0.1:5005/          # 200 即成功
```

或一条命令（脚本内含 sha256 校验、探活、失败提示）：

```bash
curl -fsSL https://raw.githubusercontent.com/cainiaoC4/LegacyGwent/Kv/deploy/install.sh | sudo bash -s -- latest
```

升级 / 回滚都是 `bash install.sh <tag>`：`latest` 走 `releases/latest/download/`，
指定 tag 走 `releases/download/vX.Y.Z/`，清单里的镜像 tag 是锁定的，天然可回滚。

## 配置与约束

- 端口 `5005`（`Program.cs:55` 写死 `UseUrls("http://*:5005")`），只放行 TCP 5005；
  Mongo 不映射宿主端口，`server` 走容器内网 `mongodb://db:27017/gwent-diy`（`Startup.cs:65-69`）。
- 单副本：对局状态在 `GwentServerService.cs:32` 的内存字典，禁止 `replicas`/滚动重启，加人只能纵向升配。
- 日志必须限额：`ScheduledEventService.cs:85-88` 空库时递归 `ResetSeason()` 会持续刷屏。
- `diy` 线没有 `/healthz`，探活只能用 `GET /`；`aspnet:3.1` 镜像里不保证有 curl/wget，故不配容器内 healthcheck。
- GHCR 镜像名必须全小写：owner `cainiaoC4` 在镜像里写 `cainiaoc4`，CI 里用 `tr '[:upper:]' '[:lower:]'` 处理。
- 推荐硬件 2 vCPU / 4 GB / 40 GB SSD / x86_64。
- 客户端地址：`server.ini.example` 的 `Host` 改成 Debian 域名或公网 IP，或登录页输入框填
  `http://域名:5005`，重启客户端生效；`GWENT_SERVER_URL` 可覆盖。
- 服务端明文 http/ws 无 TLS；若上反代需处理 `Bootstrapper.cs:21` 的 WebSockets +
  `SkipNegotiation=true`、`Startup.cs:27` 的 `ClientTimeoutInterval=90s`，
  且 `ServerConfig.cs:152,160` 会给无端口 URL 补 `:5005`，标准 443 需改该逻辑或显式写 `:443`。
