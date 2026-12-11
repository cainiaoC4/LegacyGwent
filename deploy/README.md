# Kv-premium 镜像型发布与 Debian 部署

基于发布线 `integrate/pr824-premium-sep26`（.NET 10 / premium 内容）移植的部署链路。
程序本体是 GHCR 镜像，GitHub Release 只挂部署清单。参考 AFFiNE 自托管的清单型发布。

```mermaid
flowchart LR
  subgraph CI["GitHub Actions（push tag kv-*）"]
    A["checkout Kv-premium"] --> B["docker build<br/>context: src/Cynthia.Card<br/>Dockerfile: sdk:10.0 → runtime-deps:10.0"]
    B --> C["push ghcr.io/...:kv-X<br/>+ :stable"]
    C --> D["生成锁定 tag 的<br/>docker-compose.yml + SHA256SUMS"]
    D --> E["softprops/action-gh-release<br/>挂到 Release 资产"]
  end
  subgraph HOST["Debian 私服"]
    F["curl releases/download/kv-X/<br/>docker-compose.yml"] --> G["docker compose pull && up -d"]
    G --> H["从 GHCR 拉镜像"]
  end
  E --> F
  C --> H
```

## 与 diy 线（Kv 分支）的差异

| 项 | `Kv`（diy） | `Kv-premium`（发布线） |
|---|---|---|
| 服务端 | `netcoreapp3.0`，Dockerfile `sdk:3.1` / `aspnet:3.1` | `net10.0` self-contained，`sdk:10.0` / `runtime-deps:10.0` |
| 探活 | 无 `/healthz`，GET `/` | `Startup.cs:117` `MapHealthChecks("/healthz")` |
| 端口 | `Program.cs:55` 写死 5005 | `ASPNETCORE_URLS ?? "http://*:5005"`，compose 显式设 5005 |
| Mongo | `MongoDB.Driver 2.13.0` / `mongo:4.2` | `MongoDB.Driver 3.9.0` / `mongo:4.4.29`（`scripts/dev-common.ps1:9` 官方开发组合） |
| 客户端地址 | `server.ini` / 登录页输入框 | `Bootstrapper.cs` 的 `GWENT_SERVER_URL` → `Resources/ServerEndpoint.txt` → `DefaultServerUrl` |
| Android cleartext | `AndroidCleartextPostprocessor.cs` | `DiyAiAndroidManifestPostprocessor.cs:35` 已设 `usesCleartextTraffic=true` |
| 客户端内容 | 普通资源 | CI 用 `.github/actions/prepare-premium-content` + `scripts/premium-content.py restore` 恢复 premium 资源 |

## 安装

```bash
curl -fsSL --connect-timeout 30 --max-time 120 --retry 5 --retry-all-errors --retry-delay 2 \
  https://raw.githubusercontent.com/cainiaoC4/LegacyGwent/Kv-premium/deploy/install.sh \
  | bash -s -- kv-2.2.1
```

`install.sh` 会拉 `docker-compose.yml` + `SHA256SUMS`、校验、`docker compose pull && up -d`，再用 `/healthz` 探活。
必须显式指定 `kv-*` tag，不能用 `latest` —— 官方 `tagged-release` 也会创建 Release，`releases/latest/download` 可能指向官方客户端 Release。

## 客户端连私服

地址写在 `Assets/StreamingAssets/server.ini`，**随包发布**，玩家零配置：解压即连，不用填地址、不用设环境变量。
发布方在出包前（或换服时）编辑这个文件即可，格式见 `deploy/server.ini.example`：

```ini
[Server]
Host=photos.sangxinc.top
Port=443
Scheme=https
```

`Bootstrapper.cs:17` 调 `ServerConfig.Load()`，`:21` 用 `ServerConfig.Url`（已含 `/hub/gwent`）。
`ServerConfig.cs` 只读 `Application.streamingAssetsPath/server.ini`：桌面端是 `*_Data/StreamingAssets/server.ini`，
Android 在 APK 内，走 `UnityWebRequest`。`Host` 支持域名或 IP，`Scheme=https` 时默认端口 443、`http` 时 5005，
也可用整行 `Url=https://photos.sangxinc.top`。

**换服成本**：改 ini → 重新压缩分发，不用重跑 Unity 构建。桌面端直接替换包内的
`*_Data/StreamingAssets/server.ini`；Android 的 ini 在 APK 内，需要一并重新出包。
`GWENT_SERVER_URL` 仅保留给开发/回归测试覆盖，玩家不需要设置。

## 发布

```bash
git tag kv-2.2.1
git push origin kv-2.2.1
```

`push tag kv-*` 触发 `server-image-release`；`release.yml` 的 `v*` 不匹配，不会触发官方 5 平台 Unity 构建。

## 本机一键验证

`scripts/verify_build.bat` / `scripts/verify_build.ps1` 会做环境检查、刷新 `Cynthia.Card.Common.dll`、
Unity 编译检查、Android / Windows 打包。`Assets/Editor/VerifyBuild.cs` 在 `BuildPipeline.BuildPlayer` 之前
调用 `AddressableAssetSettings.BuildPlayerContent(out result)`，否则头像/饰品等 Addressable 贴图会退化成白色占位方块。
