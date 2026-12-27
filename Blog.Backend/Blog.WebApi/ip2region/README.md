# 离线 IP 地理库（ip2region）

后台「读者 → 地域」统计使用离线 IP 库解析 `Country / Region / City`，**不调用任何在线 IP API**。
解析库是 NuGet 包 `IP2Region.Net` 3.0.2（Apache-2.0），数据文件是官方仓库的
`data/ip2region_v4.xdb`（IPv4，约 10.6 MiB）。

## 文件来源与校验

| 项 | 值 |
|---|---|
| 上游仓库 | <https://github.com/lionsoul2014/ip2region> |
| 数据文件 | `data/ip2region_v4.xdb` |
| 上游提交 | `6a53f6acfca7c3a5bdaa953cd1745fc7dc6b920f`（master，2026-12-23） |
| 下载镜像 | `https://cdn.jsdelivr.net/gh/lionsoul2014/ip2region@master/data/ip2region_v4.xdb` |
| SHA-256 | `6521281ff8f6a9c03559cf8b140fc7d7e884e1d56fb439cc3e32dc533c8aea4e` |
| 许可 | Apache-2.0 OR MIT（见同目录 `LICENSE.md`） |
| 覆盖范围 | 仅 IPv4；IPv6 地址不解析（返回空地域），如需 IPv6 请另行评估 `ip2region_v6.xdb`（约 35 MiB） |

构建时该目录随项目复制到输出/发布目录（见 `Blog.WebApi.csproj` 的 `Content` 项），
容器部署无需额外挂载。若要从镜像外挂载更新版本的数据文件，可设置环境变量
`IP2REGION_DB_PATH`（或配置 `Analytics:Geo:XdbPath`）指向挂载路径；解析器检测不到文件时
不会影响采集，只是 `Country / Region / City` 为空并在启动日志里给出告警。

## 更新方式

1. 从上游仓库下载新的 `ip2region_v4.xdb` 覆盖本目录文件；
2. 更新上表的提交与 SHA-256；
3. 确认 `LICENSE.md` 仍与上游一致；
4. 运行 `Ip2RegionGeoLocatorTests` 冒烟测试（会加载真实 xdb 验证解析）。

## 字段映射

xdb 返回的区划串形如 `国家|区域|省份|城市|ISP`（例如 `中国|0|广东省|深圳市|电信`）：

- `Country` ← 第 1 段（国家）
- `Region` ← 第 3 段（省份 / 州）
- `City` ← 第 4 段（城市）
- 值为 `0`、空串或内网/回环地址时视为未知（三列均为 null），不会把「内网IP」写进统计。

ISP 不落库，避免把运营商信息混进地域维度。
