# GradMatch · 毕业设计师生双选系统

GradMatch 是面向高校院系的毕业设计选题平台，基于 .NET 10、ASP.NET Core MVC 和 SQL Server 构建。学生按兴趣填报志愿，教师根据申请材料和课题名额决定录取，教务人员可以导出尚未匹配到课题的学生名单，逐一跟进。

[文档首页](doc/README.md) · [本地部署](doc/deployment.md) · [使用指南](doc/usage.md) · [系统设计](doc/design.md) · [业务回归用例](doc/testing.md)

## 一轮双选如何进行

| 阶段 | 谁来操作 | 可以做什么 |
| --- | --- | --- |
| 准备 | 教务人员 | 从 Excel 批量导入师生，按学年设置志愿上限、报名时间和审核时间 |
| 发布 | 教师 | 填写课题要求、适用专业和名额，邀请其他教师联合指导 |
| 报名 | 学生 | 检索和收藏课题，提交个人陈述，可附一份 PDF，报名期内可修改待审陈述或撤回志愿 |
| 审核 | 教师 | 查看报名名单和申请材料，在名额范围内录取学生 |
| 公布 | 教务人员、师生 | 按批次即时公布或在审核结束后统一公布，学生查看指导教师，教师查看指导名单 |

## 多个志愿如何处理

**每名学生跨批次最多保留一条有效录取。** 例如，一名学生同时报名了「图书借阅趋势分析」和「实验室预约数据分析」。当第一个课题的教师确认录取时，系统会再次核对名额和报名状态，并在同一笔事务中让另一条待审志愿失效。

- **办理退出或更正录取**后，系统释放名额。因本次录取而失效的志愿，若课题仍在发布、审核尚未截止且结果尚未统一公布，就会恢复为待审。学生主动撤回或教师已拒绝的志愿不会恢复。
- **错过报名**且本批次从未报名的学生，可以在审核期内[申请一次个人补报](doc/usage.md#错过报名后的个人补报)。教务批准后，申请进入教师的待审名单，不预留名额。

## 本地运行

需要 Windows、PowerShell 7、.NET 10 SDK 和启用混合身份验证的 SQL Server 2022 或 2025。以下命令均在仓库根目录执行。

```powershell
dotnet restore Graduation.sln --locked-mode
dotnet build Graduation.sln -c Release --no-restore -m:1
dotnet dev-certs https --check
```

首次运行请按[部署指南](doc/deployment.md#首次建库)创建 `Graduation_Demo`、配置 SQL Server 证书并初始化数据库。已有数据库请先核对[升级步骤](doc/deployment.md#升级旧库)。

```powershell
if (-not $env:ConnectionStrings__Graduation) {
    $env:ConnectionStrings__Graduation = Read-Host '应用连接串' -MaskInput
}
$env:ASPNETCORE_URLS = 'https://localhost:7141'
dotnet run --project src/Graduation.Web -c Release --no-build --no-launch-profile
```

打开 [本机登录页](https://localhost:7141/login)，按[示例流程](doc/usage.md#用示例数据走完一次双选)依次体验学生报名、教师审核和结果查询。

> [默认账号](doc/deployment.md#默认账号)使用公开初始密码，仅供隔离的本机环境使用。当前初始化工具只支持演示库和测试库。

## 代码结构

[Graduation.sln](Graduation.sln) 包含四个应用项目和一个测试项目。以一次录取为例，Web 层接收审核请求，应用层定义用例和数据契约，基础设施层调用 [SQL Server 存储过程](database/065-review-approve.sql)，由数据库在事务内检查权限、行版本和剩余名额，并写入操作日志。

| 目录 | 职责 |
| --- | --- |
| [Graduation.Web](src/Graduation.Web/) | ASP.NET Core MVC 控制器、Razor 视图、Cookie 会话与权限过滤 |
| [Graduation.Application](src/Graduation.Application/) | 用例接口、请求与响应模型、认证契约 |
| [Graduation.Domain](src/Graduation.Domain/) | 账号等领域模型 |
| [Graduation.Infrastructure](src/Graduation.Infrastructure/) | SQL Server 数据访问、连接检查与异常处理 |
| [database](database/) | 表结构、存储过程、授权、迁移与示例数据 |
| [tests](tests/) | HTTP 回归测试、数据库部署工具与 SQL 测试脚本 |

## 开发与依赖

构建后可以先运行无需数据库的检查。HTTP 回归需要本机 HTTPS 开发证书，证书指纹设置和隔离测试库配置见[验证说明](doc/deployment.md#验证)。

```powershell
./tests/Test-DeploymentPlan.ps1
dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll
```

[第三方组件与许可证](third_party/README.md)列出了直接依赖、传递依赖和再分发条款。分发应用时请保留相应的许可证和声明文件。

开发过程中使用了 OpenAI Codex 辅助设计、编码、测试和文档编写。
