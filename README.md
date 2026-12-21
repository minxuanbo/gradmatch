# 毕设报名管理系统

基于 .NET 10、ASP.NET Core MVC、Razor 和 SQL Server 的本科毕业设计师生双选系统。

学生可以检索课题、提交志愿、申请个人补报并查看录取结果。教师可以发布课题、邀请联合指导教师并审核报名。管理员负责账号、批次、补报审批、录取更正和统计。

[首次运行](#运行) · [演示账号](#默认账号) · [完整设计方案](doc/毕设报名管理系统_完整设计方案.md)

## 课程答辩

[8 分钟实机演示步骤与只读查询](doc/答辩主讲提纲.md) · [练习用实录](doc/毕设报名管理系统-答辩演示.mp4) · [视频导航](doc/答辩主讲提纲.md#视频导航)

现场直接操作网站和数据库。管理员演示账号、角色和权限，教师发布一个名额的课题，两名学生报名。教师比较个人陈述后录取一人，办理退出，再录取另一人。异常场景使用空白个人陈述的字段校验，全程留在业务页面。

逐组检查时使用[代码与文档检查 PPT](doc/代码与文档检查答辩.pptx)、[教师审核录取需求卡](doc/教师审核录取需求卡.md)和[六项检查速查](doc/代码与文档检查速查.md)。实机演示独立进行。

## 交付物与验证范围

| 任务书 | 内容与位置 |
|---|---|
| D1 源码 | [Graduation.sln](Graduation.sln) 含四个应用项目与一个测试项目，各有依赖锁文件。发布目录为 `output/`。 |
| D2 数据库 | [数据库脚本](database/) 与 [初始化脚本](Initialize-AuthDatabase.ps1) 建表、授权并生成 3 个角色、34 个权限点、1 名管理员、3 名教师和 5 名学生。 |
| D3 说明 | 本文列出部署、验证、演示账号、AI 使用范围、外部代码来源和许可证。原许可见 [third_party](third_party/)。 |
| D4 设计 | [完整设计方案](doc/毕设报名管理系统_完整设计方案.md) 第 2–8 节说明约束、类图、状态机、权限与调用链，第 9–11 节列出 12 条界面规范、8 条非功能性需求和验收方法。 |
| D5 现场演示 | 按 [8 分钟提纲](doc/答辩主讲提纲.md) 操作。需现场打开数据库，演示主流程和至少一个异常。 |

原版已有 6 条非功能性需求的验证记录。N05 需要 5 名新用户试用，N08 需要在第二台电脑计时部署，均待实测。发布目录依赖 ASP.NET Core 10 运行时，首次运行仍需配置 SQL Server、连接串和证书。提交包不含真实数据库、私钥或云端账号凭据。

## 页面与操作

- 工作区根据当前权限展示真实数据。学生查看报名进度，教师查看联合指导邀请，管理员查看批次日程。点击数字卡片可进入对应列表。数据暂时不可用时显示“—”，可以重新加载。
- 将鼠标移到右上角姓名旁的三点菜单，或在手机上点按，即可修改密码或退出登录。键盘可用 Enter 展开、Tab 选择、Esc 收起。首次改密期间只开放改密页和退出操作。
- 手机端通过左上角按钮打开导航。课题列表可横向滑动，右侧保留“详情”入口。提交个人陈述时显示字数，PDF 附件须为单个文件且不超过 5 MB。
- 重要操作会弹出确认框。断网时保留当前页面并阻止提交。遇到版本冲突，先核对最新状态再操作，避免重复提交。

### 批量导入师生

1. 在「用户管理 → 批量导入」下载 Excel 模板。操作者须同时具备 `user.create` 和 `user.grant`。只有新建权限时仍可单独创建账号。
2. 在“用户导入”工作表从第 2 行填写，一行一人。身份可混填，专业从下拉列表选择。保留工作表名称、顺序和六列表头。登录名、学号、工号按文本填写，保留前导零。不要填写密码或使用公式。

| 身份 | 登录名 | 姓名 | 学号 | 专业 | 工号 |
|---|---|---|---|---|---|
| 教师 | teach01 | 陈老师 | | | 0008 |
| 学生 | stu01 | 李同学 | 0021 | 软件工程 | |

3. 上传一份不超过 1 MB、最多 200 人的 `.xlsx`。检查预览中的教师和学生人数、姓名、编号及专业，15 分钟内点击「确认导入」。系统按身份分配同名角色。角色须已启用且能修改本人密码。兼任身份或自定义角色请使用单个新建和分配角色功能。
4. 文件问题按行提示。确认时如与已有登录名、学号或工号冲突，整批撤销，不会修改已有账号。若网络中断，请先在用户列表核对是否已创建。
5. 成功后立即下载临时密码表，逐人私下分发，再安全删除。不要将整表发到群里或在投影上打开。每人使用独立临时密码，首次登录强制改密。离开结果页后如遗失密码，请由有权限的管理员重置。

## 功能

- 账号认证：登录、首次改密、本人改密、登出、会话失效与登录失败限制。
- 用户与权限：单个新建、Excel 批量导入师生、角色管理、权限点启停和角色授权。
- 批次管理：学年、志愿数、报名与审核时间窗、报名开关和先后顺序限制。
- 课题管理：发布、编辑、撤回、提前停止报名、课题检索和个人收藏。
- 学生报名：提交陈述、可选 PDF、修改待审陈述、主动撤回与志愿额度控制。
- 审核与退出：名单查看、通过、不通过、二次确认退出和异常更正。
- 联合指导：邀请、接受、拒绝、退出联指、移除联指和移交主指导。
- 结果与统计：结果公布、我的毕设、我指导的学生、全局统计和 XLSX 导出。
- 日志与安全：操作日志、退出记录、统一写锁、行版本并发控制和响应禁用缓存。

## 技术栈

| 项目 | 作用 |
|---|---|
| `Graduation.Domain` | 账号等基础领域模型 |
| `Graduation.Application` | 用例接口、输入输出和认证契约 |
| `Graduation.Infrastructure` | SQL Server 存储实现、连接检查和异常映射 |
| `Graduation.Web` | MVC 控制器、Razor 视图、Cookie 会话、权限过滤与文件导出 |
| `Graduation.Tests` | 离线 HTTP 回归、部署计划和真实库验收入口 |

## 目录

```text
.
├── database/                      数据库建表、存储过程、授权和种子脚本
├── doc/                           设计方案、实机演示与逐组检查材料
├── output/                        可直接运行的发布程序与运行依赖
├── src/                           分层应用程序源码
│   ├── Graduation.Application/    用例接口、输入输出和认证契约
│   ├── Graduation.Domain/         账号等基础领域模型
│   ├── Graduation.Infrastructure/ SQL Server 存储实现、连接检查和异常映射
│   └── Graduation.Web/            MVC 控制器、Razor 视图、Cookie 会话、权限过滤与文件导出
├── tests/                         自动化测试、部署工具和验收脚本
├── third_party/                   第三方依赖与许可证
├── Graduation.sln
├── Initialize-AuthDatabase.ps1    数据库初始化脚本
└── README.md
```

## 报名与退出规则

- 志愿上限按课堂示例执行。配置 1 可同时报 1 题，配置 3 可同时报 3 题。提交前检查本批次待审核数是否小于上限。同一学生同一课题只允许一条报名记录，撤回后可以改报其他课题。
- 同一学生跨批次最多有一条有效录取。审核通过后，其余待审报名自动失效，原因是“已被其他课题录取”。只要录取仍有效，就不能再报名。
- 学生不能自行退出。指导教师核实后办理退出，或由管理员更正异常录取。系统在同一事务内释放名额、保留办理记录，并恢复由本次录取触发的失效志愿。只恢复课题仍在发布、审核尚未截止且结果尚未公布的记录。已拒绝、主动撤回和课题撤回的志愿不恢复。
- 恢复后需要指导教师重新审核。学生也可以在开放期申请其他课题。降低志愿上限时，系统会同时核对待审和可能恢复的志愿，防止恢复后超限。

### 错过报名后的个人补报

1. 学生进入「个人补报」选择课题，或从「课题详情」进入「申请个人补报」。填写漏报原因和个人陈述，确认后提交。仅在报名已截止、审核进行中且结果未公布时受理。同一学年从未报过名的学生可以申请一次，驳回后不能再申请。
2. 具有 `late.review` 权限的教务人员进入「补报审批」，核实情况后批准或填写驳回原因。审批人不能处理自己的申请。申请不预留名额，到期仍未处理则失效。
3. 批准时再次检查学生资格、课题、审核期限及名额。仅批准成功才生成一条待审核报名，教师仍按原流程选人。教师只看到个人陈述，学生可在「个人补报」查看处理进度和驳回原因。统一公布前不会通过补报入口公开真实录取人数。

正常报名截止时间不变。个人补报不用重新打开整批报名，也不能用来追加志愿。可在隔离测试库运行 [补报回归脚本](tests/Graduation.Tests/Sql/LateApplicationFixture.sql) 核对 15 组场景。

## 运行

以下步骤适用于 Windows、PowerShell 7、.NET 10 SDK 和启用混合身份验证的 SQL Server 2022 或 2025。命令均从仓库根目录执行。已发布的 `output/` 依赖 ASP.NET Core 10 共享运行时。

### 1. 编译和 HTTPS

```powershell
dotnet restore Graduation.sln --locked-mode
dotnet build Graduation.sln -c Release --no-restore
dotnet dev-certs https --check
```

如果访问 localhost 时浏览器提示“您的连接不是私密连接”，请先核对地址和开发证书。仅在确认是自己电脑的 .NET 开发证书后运行 `dotnet dev-certs https --trust` 并核对系统提示，再重启浏览器。浏览器和本机 HTTPS 回归测试都要使用此证书。SQL Server 使用独立的服务器证书。

### 2. 首次建库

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

### 3. 初始化或升级

如果已经部署了 `c0537d6` 对应的数据库，本次界面和密码规则更新只需重新构建、重启站点，无需执行数据库脚本。已有账号密码及首次改密状态保持不变。

在 PowerShell 中隐藏输入应用连接串，避免密码进入命令历史。随后按提示输入部署连接串。

```powershell
$env:ConnectionStrings__Graduation = Read-Host '应用连接串' -MaskInput
# 仅对首次安装的空库运行
./Initialize-AuthDatabase.ps1 -Interactive
```

**从 `8eda4ae` 或已包含 107 的完整旧库升级**时，先备份数据库、停止站点并完成第 1 步的重新编译。使用已有应用登录和部署身份，跳过建库及上面的空库初始化命令，改用以下命令。

```powershell
$env:ConnectionStrings__Graduation = Read-Host '原应用连接串' -MaskInput
./Initialize-AuthDatabase.ps1 -Interactive -UpgradeRules
```

升级包含 [108 个人补报](database/108-late-applications.sql)，默认将独立的补报审批权限授给内置管理员角色。升级在事务内替换有效录取唯一索引和相关存储过程，保留用户、密码、批次及历史报名。旧数据中的志愿配置值保持原数值，实际可报上限从 L−1 变为 L。升级不会追溯重开以前已办理退出的记录。交互脚本会显示本机受限配置目录，不要将目录中的连接信息上传或分享。

### 4. 启动站点

```powershell
# 新开终端时需重新输入应用连接串
if (-not $env:ConnectionStrings__Graduation) {
    $env:ConnectionStrings__Graduation = Read-Host '应用连接串' -MaskInput
}
$env:ASPNETCORE_URLS = 'https://localhost:7141'
dotnet run --project src/Graduation.Web -c Release --no-build --no-launch-profile
```

访问 [本机登录页](https://localhost:7141/login)。首次登录需要修改密码。演示库的种子批次报名窗口在初始化约 24 小时后结束，随后进入审核期。现场演示前请在批次管理页检查时间。要重新生成发布目录，可运行 `dotnet publish src/Graduation.Web -c Release -o output -p:DebugType=None`，再在 `output` 目录中运行 `dotnet Graduation.Web.dll`。

### 5. 验证

- 批量导入的自动测试见 [UserImportTests.cs](tests/Graduation.Tests/UserImportTests.cs)。若测试机未信任本机开发证书，可仅为测试进程设置环境变量 `GRADUATION_TEST_CERT_SHA256`，值为已核实的 localhost 开发证书 SHA-256 指纹（64 位十六进制）。该选项不影响 Web 应用。
- 离线回归使用 `dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll`。数据库部署计划用 `./tests/Test-DeploymentPlan.ps1` 检查。
- 真实数据库测试应单独创建 `Graduation_Test`，将建库语句和两条连接串中的库名、应用登录分别替换为 `Graduation_Test`、`GraduationTestWeb`，使用独立密码。仅对空测试库执行 `./Initialize-AuthDatabase.ps1 -Interactive -ReadyTestAccounts`。此模式不加载演示课题。
- 测试库部署后，以部署身份在 SSMS 打开 [志愿回归脚本](tests/Graduation.Tests/Sql/WishRecoveryFixture.sql)，选中 `Graduation_Test` 执行。它核对上限 1 和 3、调低上限、退出恢复、撤题排除、重新录取、当前归属和管理员更正，最后回滚测试记录。

## 默认账号

以下为 `Initialize-AuthDatabase.ps1 -Interactive` 首次初始化空库时创建的账号。**只在隔离的本机演示环境中使用公开初始密码。** SQL Server 登录密码须另设随机强密码。

| 角色 | 账号 | 演示库 Graduation_Demo | 测试库 Graduation_Test |
|---|---|---|---|
| 管理员 | `admin` | `123456` | `dotnetadmin` |
| 教师 | `T01`、`T02`、`T03` | `123456` | `dotnetuser` |
| 学生 | `S01`、`S02`、`S03`、`S04`、`S05` | `123456` | `dotnetuser` |

1. 首次进入演示库时，在“旧密码”中填写初始密码。新密码至少需要 8 个字符，建议使用字母和数字组合，最长 128 个字符，且不能沿用旧密码。保存后用新密码重新登录。
2. 如果演示库是在本次更新前建好的，未改密账号仍使用当时的密码（旧版交互初始化与上表测试库一致）。已改密账号使用自己的密码。升级不会重置任何账号。
3. 管理员在页面中新建账号或重置密码时，系统单独生成随机临时密码，仅展示一次。请通过安全渠道交给本人。改密或重置会使旧会话失效。
4. 测试库默认也要求首次改密。仅测试库可使用 `-ReadyTestAccounts`，此时只有 `S05` 保留首次改密流程。

## 外部代码与许可证

项目使用以下第三方组件，原始许可证与声明文件保存在 `third_party/`。

| 组件 | 版本 | 来源地址 | 许可证 |
|---|---|---|---|
| Microsoft.Data.SqlClient | 8.0.0 | [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT；随附 NOTICE 含 SNI 条款 |
| Microsoft.Bcl.Cryptography | 10.0.16 | [dotnet/dotnet@70751fc](https://github.com/dotnet/dotnet/tree/70751fcf866e05a69b085a8d9e233b5da81aef80) | MIT |
| Microsoft.Data.SqlClient.Extensions.Abstractions | 8.0.0 | [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT |
| Microsoft.Data.SqlClient.Internal.Logging | 8.0.0 | [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT |
| Microsoft.Data.SqlClient.SNI.runtime | 8.0.0 | [项目页](https://aka.ms/sqlclientproject) | 微软软件许可条款（非 MIT） |
| Microsoft.SqlServer.Server | 1.0.0 | [dotnet/SqlClient](https://github.com/dotnet/sqlclient) | MIT |
| Microsoft.Extensions.Caching.Abstractions | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Caching.Memory | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Logging.Abstractions | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Options | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Primitives | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Configuration.ConfigurationManager | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Diagnostics.EventLog | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Security.Cryptography.Pkcs | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Security.Cryptography.ProtectedData | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Threading.RateLimiting | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |

## AI 使用声明

本项目使用 OpenAI Codex 辅助需求分析、架构和数据库设计、SQL 存储过程、ASP.NET Core MVC 页面与服务端逻辑、部署工具、自动化测试、缺陷修复和交付文档编写。
