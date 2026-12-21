# GradMatch 本地部署与测试

[文档首页](README.md) · [首次建库](#首次建库) · [升级旧库](#升级旧库) · [默认账号](#默认账号) · [验证](#验证) · [业务回归用例](testing.md)

[部署工具](../tests/Graduation.Tests/AuthDatabaseDeployment.cs)只接受 `Graduation_Demo` 和 `Graduation_Test`。前者含示例课题，后者用于隔离测试。交互模式会创建使用公开初始密码的账号，请将站点限制在本机，避免使用真实师生数据。

以下步骤适用于 Windows、PowerShell 7、.NET 10 SDK 和启用混合身份验证的 SQL Server 2022 或 2025。命令均从仓库根目录执行。已发布的 `output/` 依赖 ASP.NET Core 10 共享运行时。

## 编译和 HTTPS

```powershell
dotnet restore Graduation.sln --locked-mode
dotnet build Graduation.sln -c Release --no-restore -m:1
dotnet dev-certs https --check
```

若尚未生成开发证书，先运行 `dotnet dev-certs https`。如果访问 localhost 时浏览器提示“您的连接不是私密连接”，请先核对地址和开发证书。仅在确认是自己电脑的 .NET 开发证书后运行 `dotnet dev-certs https --trust` 并核对系统提示，再重启浏览器。浏览器和本机 HTTPS 回归测试都要使用此证书。SQL Server 使用独立的服务器证书。

## 首次建库

在 SSMS 中以有建库和创建登录权限的身份连接目标实例，在 master 中执行下列脚本。脚本检测同名对象后会停止。先把示例密码替换为随机强密码，不要将密码写进仓库。

```sql
USE master;
IF DB_ID(N'Graduation_Demo') IS NOT NULL OR SUSER_ID(N'GraduationDemoWeb') IS NOT NULL
    THROW 50001, 'Database or login already exists.', 1;
CREATE DATABASE [Graduation_Demo];
ALTER DATABASE [Graduation_Demo] SET ALLOW_SNAPSHOT_ISOLATION ON;
CREATE LOGIN [GraduationDemoWeb] WITH PASSWORD = N'<替换为随机强密码>',
    DEFAULT_DATABASE = [Graduation_Demo], CHECK_POLICY = ON;
```

- 部署身份需要在目标库内创建表、过程、索引和用户，能查看该 SQL 登录并授予执行权限。应用登录的默认数据库必须是目标库，不能是 `sa` 或 `sysadmin`。初始化脚本负责创建应用数据库用户并授权。
- 使用受信任且名称匹配的 SQL Server 证书。若本地实例使用自签证书，可从可信渠道取得并核对**该实例的公开证书**，在两个连接串中都加上 `Server Certificate=C:\certs\sql.cer;` 进行精确匹配。证书变更后需要重新核对。项目拒绝 `TrustServerCertificate=True` 和未加密连接。
- 两个连接串的服务器名和库名必须一致。命名实例需把 `localhost` 改为实际实例名。部署连接串示例为 `Server=localhost;Database=Graduation_Demo;Integrated Security=True;Encrypt=True;`。应用连接串示例为 `Server=localhost;Database=Graduation_Demo;User ID=GraduationDemoWeb;Password=<实际密码>;Encrypt=True;`。

## 初始化空库

仅对新建的空库执行。先在 PowerShell 中隐藏输入应用连接串，避免密码进入命令历史。随后按提示输入部署连接串。

```powershell
$env:ConnectionStrings__Graduation = Read-Host '应用连接串' -MaskInput
# 仅对首次安装的空库运行
./Initialize-AuthDatabase.ps1 -Interactive
```

交互脚本会在本机临时目录中保存两份含明文连接串的 JSON 文件，并限制目录访问权限。请妥善保管，不要提交到版本库。首次安装完成后直接[启动站点](#启动站点)。

## 升级旧库

对于已完整部署至 `107-transfer-lead.sql`、尚未部署 `108-late-applications.sql` 的旧库（包括 `8eda4ae`），先备份数据库、停止站点并重新构建 Release 版本。使用已有应用登录和部署身份，跳过建库及上面的空库初始化命令，改用以下命令。

```powershell
$env:ConnectionStrings__Graduation = Read-Host '原应用连接串' -MaskInput
./Initialize-AuthDatabase.ps1 -Interactive -UpgradeRules
```

升级包含 [108 个人补报](../database/108-late-applications.sql)，默认将独立的补报审批权限授给内置管理员角色。升级在事务内替换有效录取唯一索引和相关存储过程，保留用户、密码、批次及历史报名。旧数据中的志愿配置值保持原数值，早期版本按 L−1 限制的批次升级后可报 L 个志愿。升级不会追溯重开以前已办理退出的记录。

## 启动站点

```powershell
# 新开终端时需重新输入应用连接串
if (-not $env:ConnectionStrings__Graduation) {
    $env:ConnectionStrings__Graduation = Read-Host '应用连接串' -MaskInput
}
$env:ASPNETCORE_URLS = 'https://localhost:7141'
dotnet run --project src/Graduation.Web -c Release --no-build --no-launch-profile
```

访问 [本机登录页](https://localhost:7141/login)。首次登录需要修改密码。演示库的种子批次报名窗口在初始化约 24 小时后结束，随后进入审核期。试用前请在批次管理页检查时间。

## 发布站点

要重新生成发布目录，可运行 `dotnet publish src/Graduation.Web -c Release -o output -p:DebugType=None`，再在 `output` 目录中运行 `dotnet Graduation.Web.dll`。

## 默认账号

以下为 `Initialize-AuthDatabase.ps1 -Interactive` 首次初始化空库时创建的账号。**只在隔离的本机演示环境中使用公开初始密码。** SQL Server 登录密码须另设随机强密码。

| 角色 | 账号 | 演示库 Graduation_Demo | 测试库 Graduation_Test |
|---|---|---|---|
| 管理员 | `admin` | `123456` | `dotnetadmin` |
| 教师 | `T01`、`T02`、`T03` | `123456` | `dotnetuser` |
| 学生 | `S01`、`S02`、`S03`、`S04`、`S05` | `123456` | `dotnetuser` |

1. 首次进入演示库时，在“旧密码”中填写初始密码。新密码至少需要 8 个字符，建议使用字母和数字组合，最长 128 个字符，且不能沿用旧密码。保存后用新密码重新登录。
2. 已有演示库中，未改密账号仍使用当时的密码（旧版交互初始化与上表测试库一致）。已改密账号使用自己的密码。升级不会重置任何账号。
3. 管理员在页面中新建账号或重置密码时，系统单独生成随机临时密码，仅展示一次。请通过安全渠道交给本人。改密或重置会使旧会话失效。
4. 测试库默认也要求首次改密。仅测试库可使用 `-ReadyTestAccounts`，此时只有 `S05` 保留首次改密流程。

## 验证

在仓库根目录完成 Release 构建后，可以先检查脚本顺序和参数绑定，再运行 HTTP 回归。两项检查都无需连接 SQL Server。

```powershell
./tests/Test-DeploymentPlan.ps1
dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll
```

若测试机未信任本机开发证书，可仅为测试进程设置环境变量 `GRADUATION_TEST_CERT_SHA256`，值为已核实的 localhost 开发证书 SHA-256 指纹（64 位十六进制）。该选项只影响[测试客户端](../tests/Graduation.Tests/AuthHttpClient.cs)。批量导入的自动测试见 [UserImportTests.cs](../tests/Graduation.Tests/UserImportTests.cs)。

### 数据库回归

- 真实数据库测试应单独创建 `Graduation_Test`，将建库语句和两条连接串中的库名、应用登录分别替换为 `Graduation_Test`、`GraduationTestWeb`，使用独立密码。仅对空测试库执行 `./Initialize-AuthDatabase.ps1 -Interactive -ReadyTestAccounts`。此模式不加载演示课题。
- 测试库部署后，以部署身份在 SSMS 打开 [志愿回归脚本](../tests/Graduation.Tests/Sql/WishRecoveryFixture.sql)，选中 `Graduation_Test` 执行。它核对上限 1 和 3、调低上限、退出恢复、撤题排除、重新录取、当前归属和管理员更正，最后回滚测试记录。
- 在同一隔离测试库执行[个人补报回归脚本](../tests/Graduation.Tests/Sql/LateApplicationFixture.sql)，核对 15 组补报场景。
