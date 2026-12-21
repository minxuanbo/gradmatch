# GradMatch 系统设计

[文档首页](README.md) · [使用指南](usage.md) · [部署与测试](deployment.md) · [业务回归用例](testing.md)

本文说明毕业设计双选中的权限、状态和数据约束。重点讨论谁能审核一份报名、多个志愿如何确定唯一归属、录取发生变更时哪些志愿可以恢复。

[业务规则](#rules) · [类图](#classes) · [状态机](#states) · [权限矩阵](#permissions) · [Chen E-R 图](#chen-er) · [数据库](#database) · [并发事务](#transactions) · [页面接口](#pages) · [界面规范](#ui)

## 1　双选流程概览

每份志愿对应一条报名记录。审核通过后，这条记录同时确定学生的当前课题和占用的名额。系统在同一笔事务中关闭该生的其他待审志愿，并记录审核人和时间。主指导与已接受邀请的联合指导教师（下文简称联指）共用同一份报名名单。

系统采用 ASP.NET Core MVC、Razor 和 SQL Server。Web 层验证会话和操作权限，数据库根据账号权限和师生关系限定数据范围。报名、录取、退出等写操作通过存储过程执行。项目分层和请求示例见[页面接口与数据流](#pages)。

### 1.1　如何查找一条业务规则

从[规则表](#rules)中的 R 编号可以找到数据库对象、页面和[回归用例](testing.md#workflows)。例如，要排查同一学生被重复录取的风险，可从 R5 查到审核页 P10、[录取事务](#approval)和并发用例 [X02](testing.md#concurrency)。

K 表示具体的边界条件，P 表示页面，U 表示界面规范。V 和 X 分别表示功能用例和跨业务场景。

<a id="example"></a>

### 1.2　两名学生竞争最后一个名额

假设批次采用即时公布模式，两个课题都在发布中且审核尚未截止。课题甲只有 1 个名额，乙有 2 个。学生 S01 同时报甲、乙，S02 只报甲。T01 是甲的主指导，T02 接受邀请后成为甲的联指。下表中的变化都以数据库提交成功为准。

|时点|S01 → 甲|S01 → 乙|S02 → 甲|甲剩余|应在界面看见什么|
|---|---|---|---|---:|---|
|报名完成|待审核|待审核|待审核|1|甲已报名 2 人，待审人数可以多于名额|
|T02 通过 S01|已通过|失效|待审核|0|甲已满，S01 的乙显示“已被其他课题录取”|
|T01 尝试通过 S02|已通过|失效|待审核|0|拒绝本次通过，S02 不会被系统判为不通过|
|T02 核实线下沟通并办理退出|已退出|待审核|待审核|1|S01 无当前归属，甲释放一个名额，乙恢复待审核|
|审核期内 T01 通过 S02|已退出|待审核|已通过|0|S02 的“我的毕设”列出甲、T01 和 T02|

<a id="rules"></a>

## 2　业务规则与约束定位

### 2.1　业务规则与实现位置

页面编号对应[路由清单](#routes)，用例编号对应[业务回归用例](testing.md)。

|规则|判定条件与失败处理|数据库对象与实现位置|页面|回归用例|
|---|---|---|---|---|
|R1 批次|每学年唯一。批次开关和报名时间须同时允许提交；关闭报名不阻止审核|`Batch` 学年唯一键、`BatchWindowState`、`BatchSave`、`SubmitApplication`（020/050/091/098）|P05、P07|V06、V11、X01|
|R2 发布|题名、简介、要求、正整数名额、至少一个面向专业齐全，发布人自动成为唯一主指导|`Topic`、`TopicMajor`、`PublishTopic`、`ChangeTopic`（030/075）|P06、P08|V07、V08|
|R3 报名|个人陈述必填。同生同题全历史仅一份；按本批次待审份数检查志愿上限|`UQ_App_StudentTopic`、`SubmitApplication`、`EditApplicationStatement`（050/090/096/098），K01|P07、P09|V11–V13、X04|
|R4 审核|本题主指导或已接受的联指逐份处理待审报名，写办理人和时间|`ReviewTarget`、`ReviewApprove`、`ReviewReject`（060/065），§4.1、§5.2|P10|V14–V16、V20|
|R5 唯一归属|通过时关闭该生其余全部待审报名，原因固定。当前已录取者不得再报，退出或更正不抹除通过历史|`UX_Application_CurrentApproval`、`ReviewApprove`、`SubmitApplication`、`CorrectAdmission`，§7.2|P07、P09–P11、P15|V15、V21、X02、X05、X06|
|R6 退出|学生线下沟通。指导教师二次确认、填理由，已通过转已退出，释放名额|`Application` 退出字段、`RecordExit`（070）|P10、P11|V17、V20、X06|
|R7 名额|已通过人数达到名额即停止新报名和新增通过；退出或管理员更正释放名额|`Topic.Quota`、`TopicCounts`、统一写锁与各写过程，§7.3|P06、P07、P10、P15|V10、V15、X03、X07|
|R8 联合指导|一名非空主指导，可有多名已接受联指。本题查看、审核、退出同权；邀请、移除和移交仅主指导可发起|`Topic.LeadId`、`Invitation`、`SendInvitation`、`RespondInvite`、`LeaveJoint`、`RemoveJoint`、`TransferLead`（035/045/103/105/107）|P08、P10、P12–P14|V18–V20、V22、X08|
|R9 教师边界|查询先限本人参与课题，操作从报名反查课题，写过程取得锁后再次复核，越界拒绝|`TopicScope`、`ReviewTarget`、`InvitationTopic`、`LeadTopic` 及各授权过程，§5.2|P06–P08、P10、P12–P14|V09、V14、X09、X10|

### 2.2　边界条件

|编号|规则|示例与限制|
|---|---|---|
|K01 志愿数|L 为正整数，提交前本批次本人待审数 p 满足 `p < L` 时可新增|L=3 可同时报三题，第四题拒绝。L=1 可报一题。撤回后可报其他题，同一课题不能重复报名|
|K02 通过、退出和更正|按学生账号跨批次检查当前有效录取。退出或更正保留原通过时间并释放名额，同一事务调用 `RestoreInvalidatedWishes`|仅恢复 `TriggerId` 指向该录取、因他题录取失效、课题仍发布且审核未结束、结果未公布的志愿。学生可在开放期申请其他课题|
|K03 计数|“已报名人数”取本题当前 `Pending` 与 `Approved` 之和。“已通过人数”仅取 `Approved`。剩余名额为名额减已通过人数。教师在报名名单中可查全部历史状态|一人一题一行，无计数缓存表。`Exited` 和 `Corrected` 不计入当前名额，历史记录继续保留|
|K04 课题编辑、撤回与提前关闭|仅主指导可对已发布且当前通过数为零的课题编辑或撤回。撤回须记人、时间、原因，关闭待审报名和待响应邀请。提前关闭只设置 `ClosedAt/ClosedBy`，阻止新报名，不改 `State`，不批量处理已有待审|以当前录取人数判断，全部退出或更正后可再次编辑。编辑不更换批次或主指导，保留历次报名；撤回不物理删除|
|K05 面向专业|采用专业字典多选，供展示、筛选和不匹配提醒。允许不匹配的学生提交|跨专业时提示学生核对课题要求，专业不匹配不影响报名资格|
|K06 时间|业务时间以数据库 UTC `SYSUTCDATETIME()` 为准，界面按北京时间 UTC+8 输入和显示，时间窗左闭右开 `[开始, 结束)`。开关仅管新报名，管理员配置审核起止|审核窗口须满足 `ReviewStart >= RegEnd`（可相等衔接或留间隔），无绕过配置；历史冲突只提示并保留原值，调整前不得重新开放报名。撤回和退出不受报名/审核窗限制|
|K07 审核结果|不通过理由选填，未填显示“未填写理由”。默认 `Immediate` 批次通过后本人立即可见归属；`AfterReview` 批次须管理员公布结果。满额保留其他学生的待审记录|统一公布不改变审核事实和名额。未公布时学生可见虚拟状态 `Unpublished`，隐藏结果、理由和派生统计；提交新报名被拒|
|K08 变更生效|管理端修改时段或开关只约束随后受理的操作。降低 L 时将待审和由当前录取暂时关闭的已发布课题志愿一并计入，超限则拒绝保存，并提示受影响人数|不追溯篡改已受理报名。审核期结束未处理记录仍为待审核，本人可撤回；管理员可调整审核截止时间|

**关键区别**　撤回报名由学生发起，只适用于待审核。课题撤回由主指导办理。失效由系统触发。退出由指导教师办理，只适用于已通过。四种动作使用不同的入口、状态或原因。

个人补报有独立的申请和审批状态。教务批准后才创建正式报名，详细流程见[个人补报](#late)。

<a id="classes"></a>

## 3　领域类图与关联

下列两幅 Mermaid 类图按授权、双选拆开，`Account`、`Teacher`、`Student`、`Major` 在两图指同一类。图示保留关键属性、关联基数和操作，字段类型及数据库约束见 §6。实体操作表示合法业务动作，持久化时统一经过 §7 的写过程。

### 3.1　账号、身份资料与 RBAC0

```mermaid
classDiagram
  direction TB
  class Account {
    +long Id
    +string Login
    +string DisplayName
    +bool Enabled
    +bool MustChangePassword
    +int SessionVersion
    +binary RV
    +changePassword()
    +disable()
  }
  class Role {
    +long Id
    +string Name
    +bool Enabled
    +binary RV
    +assignPermissions()
  }
  class Permission {
    +string Code
    +string Label
    +bool Enabled
    +binary RV
  }
  class UserRole {
    +long UserId
    +long RoleId
  }
  class RolePermission {
    +long RoleId
    +string PermissionCode
  }
  class Teacher {
    +long UserId
    +string EmployeeNo
  }
  class Student {
    +long UserId
    +string StudentNo
  }
  class Major {
    +long Id
    +string Name
  }
  class AuditLog {
    +long Id
    +long OperatorId
    +datetime OccurredAt
    +string ActionCode
    +string ObjectType
    +long ObjectId
  }
  Account "1" -- "0..*" UserRole : 被授予
  UserRole "0..*" -- "1" Role : 对应
  Role "1" -- "0..*" RolePermission : 包含
  RolePermission "0..*" -- "1" Permission : 对应
  Account "1" -- "0..1" Teacher : 教师资料
  Account "1" -- "0..1" Student : 学生资料
  Student "0..*" -- "1" Major : 所属专业
  Account "1" -- "0..*" AuditLog : 操作者
```

一个账号可有 `0..*` 个角色，一个角色可关联 `0..*` 个权限点；`Permission.Enabled` 与 `Role.Enabled` 同时为真时该授权才进入 `dbo.EffectivePermission`。学生资料用唯一学号标识申请人，教师资料用唯一工号标识可被邀请者，二者均可选且仅说明业务主体，不直接授予权限。`AuditLog` 记录已接入的关键动作，覆盖范围见各写入过程。

### 3.2　批次、课题、邀请与报名

```mermaid
classDiagram
  direction TB
  class Batch {
    +int SchoolYear
    +int WishLimit
    +bool RegistrationEnabled
    +datetime RegStart
    +datetime RegEnd
    +datetime ReviewStart
    +datetime ReviewEnd
    +string ResultMode
    +datetime ResultsPublishedAt
    +allowsSubmission(now)
    +allowsReview(now)
  }
  class Topic {
    +long Id
    +string Title
    +int Quota
    +long LeadId
    +string State
    +datetime ClosedAt
    +long ClosedBy
    +publish()
    +edit()
    +withdraw()
    +closeRegistration()
    +remaining(approvedCount)
  }
  class TopicMajor {
    +long TopicId
    +long MajorId
  }
  class Invitation {
    +long Id
    +string State
    +long InviterId
    +long InviteeId
    +datetime HandledAt
    +datetime EndedAt
    +long EndedBy
    +string EndReason
    +accept()
    +decline()
    +cancel()
    +end()
  }
  class Application {
    +long Id
    +string Statement
    +string State
    +string PdfKey
    +datetime SubmittedAt
    +datetime ApprovedAt
    +long ReviewedBy
    +datetime ReviewedAt
    +long ExitedBy
    +datetime ExitedAt
    +datetime ClosedAt
    +long TriggerId
    +long CorrectedBy
    +datetime CorrectedAt
    +submit()
    +editStatement()
    +withdraw()
    +approve()
    +reject()
    +invalidate(reason)
    +recordExit(reason)
    +correct(reason)
  }
  class Favorite {
    +long StudentId
    +long TopicId
    +datetime CreatedAt
  }
  class LateRequest {
    +long Id
    +string Reason
    +string Statement
    +datetime Deadline
    +string Decision
    +datetime DecidedAt
    +string Feedback
  }
  class AdmissionCorrection {
    +long Id
    +long ApplicationId
    +string OriginalState
    +datetime OriginalApprovedAt
    +long CorrectedBy
    +datetime CorrectedAt
    +string Reason
  }
  class LeadTransferHistory {
    +long Id
    +long TopicId
    +long PreviousLeadId
    +long NewLeadId
    +datetime TransferredAt
  }
  class Teacher
  class Major
  class Student
  class Account
  Batch "1" -- "0..*" Topic : 归入
  Teacher "1" -- "0..*" Topic : 当前主指导
  Topic "1" -- "0..*" LeadTransferHistory : 移交记录
  Teacher "1" -- "0..*" LeadTransferHistory : 原/新主指导
  Topic "1" -- "1..*" TopicMajor : 面向
  TopicMajor "0..*" -- "1" Major : 关联
  Topic "1" -- "0..*" Invitation : 发出
  Teacher "1" -- "0..*" Invitation : 邀请人
  Teacher "1" -- "0..*" Invitation : 被邀人
  Topic "1" -- "0..*" Application : 收到
  Student "1" -- "0..*" Application : 提交
  Teacher "0..1" -- "0..*" Application : 审核
  Teacher "0..1" -- "0..*" Application : 退出办理
  Account "0..1" -- "0..*" Application : 异常更正
  Application "1" -- "0..1" AdmissionCorrection : 至多一次更正
  Application "0..1" -- "0..*" Application : 触发失效
  Student "1" -- "0..*" LateRequest : 申请补报
  Batch "1" -- "0..*" LateRequest : 所属批次
  Topic "1" -- "0..*" LateRequest : 补报目标
  Account "0..1" -- "0..*" LateRequest : 教务审批
  LateRequest "0..1" -- "0..1" Application : 批准后生成
  Student "1" -- "0..*" Favorite : 收藏
  Topic "1" -- "0..*" Favorite : 被收藏
```

每个课题恰有一位非空主指导；**联指集合**取该课题所有 `Accepted` 邀请的被邀人，`UX_Invitation_Live` 保证同题同教师至多一条 `Waiting` 或 `Accepted` 记录。`Declined`、`Cancelled`、`Ended` 均不形成当前管理权。每份报名属于一个学生和一个课题，通过课题取得批次；每份报名至多有 1 位审核人、1 位退出办理人和 1 位更正管理员。退出或更正保留原审核字段并分别追加办理记录，撤回、不通过和失效则不写通过字段。`Favorite` 以 `(StudentId, TopicId)` 为联合主键；`AdmissionCorrection` 以 `ApplicationId` 唯一保存一次异常更正；`LeadTransferHistory` 保存课题主指导移交前后人员与时间。课题的“至少一个面向专业”由发布/编辑事务校验，而不是靠可延迟外键约束实现。

<a id="states"></a>

## 4　业务状态与转换

### 4.1　报名状态与动作

```mermaid
stateDiagram-v2
  state "待审核" as Pending
  state "已撤回" as Withdrawn
  state "不通过" as Rejected
  state "失效" as Invalidated
  state "已通过" as Approved
  state "已退出" as Exited
  state "已更正" as Corrected
  [*] --> Pending : 学生报名或教务批准补报
  Pending --> Withdrawn : 本人撤回
  Pending --> Rejected : 指导教师不通过
  Pending --> Approved : 指导教师通过
  Pending --> Invalidated : 他题录取或本题撤回
  Approved --> Exited : 指导教师确认退出
  Approved --> Corrected : 管理员异常更正
  Withdrawn --> [*]
  Rejected --> [*]
  Invalidated --> Pending : 触发录取已退出或更正且仍可审核
  Invalidated --> [*] : 课题撤回或审核结束
  Exited --> [*]
  Corrected --> [*]
```

|起点 → 终点|触发和守卫|同一事务必须写入或保留|
|---|---|---|
|无 → 待审核|本人符合 R1、R3、R5、R7，课题已发布且未提前关闭；所选结果发布模式允许继续报名|学生、课题、陈述、提交时间、可选 PDF 键。失败不产生记录|
|无 → 待审核（补报）|教务批准有效补报，复核学生资格、课题余量及审核期限|新建报名并关联补报申请，漏报原因仅保存在申请中，见 §4.5|
|待审核 → 已撤回|报名本人，任何时段|撤回时间，学生身份取原记录，保留陈述|
|待审核 → 不通过|本题指导教师、审核期内、课题已发布|审核人、审核时间、可选理由。不消耗名额|
|待审核 → 已通过|同上，另需该生无有效录取且仍有名额|审核人、审核时间、首次通过时间，同时执行下面的 R5 联动|
|待审核 → 失效|同一学生其他课题通过，跨批次查找|关闭时间、原因码 `OTHER_ACCEPTED`、固定文案“已被其他课题录取”、触发报名内部编号|
|待审核 → 失效|主指导成功撤回本课题|关闭时间、原因码 `TOPIC_WITHDRAWN`、文案“课题已撤回”。办理人从课题撤回记录追溯|
|失效 → 待审核|仅限此次录取联动失效且课题仍发布、审核未结束、结果未公布|清空关闭字段及触发编号，保留原陈述、附件和报名时间|
|已通过 → 已退出|本题指导教师，已完成线下确认，二次确认且理由非空|保留审核人和通过时间，追加退出办理人、退出时间和理由。释放名额并恢复符合条件的关联志愿|
|已通过 → 已更正|持有 `admission.correct` 的管理员，二次确认且理由非空|保留审核人、审核时间和首次通过时间，追加更正人、更正时间、理由，并写入唯一 `AdmissionCorrection`。当前名额释放，恢复符合条件的关联志愿|

终点符号表示该记录无法继续操作，数据仍留存。**表外转换全部拒绝**。关闭报名、到达截止点、课题满额均不批量修改待审状态；提前关闭只阻止新报名，已有待审仍可审核。重复提交、过期页面、抢占失败不能产生第二条记录或第二次释放。`Corrected` 与 `Exited` 是不同业务动作，学生端都没有办理入口；退出和更正都不会自动录取候补。

`AfterReview` 且批次尚未公布结果时，`MyApplications` 等学生读取过程会把 `Approved`、`Rejected`、`Exited`、`Corrected` 以及因他题录取而失效（`CloseCode = 'OTHER_ACCEPTED'`）的记录投影为虚拟展示状态 `Unpublished`（待公布）。它不是数据库状态，不写回 `Application.State`；结果、原因和派生统计在公布前隐藏。管理员公布后恢复显示真实状态。`Immediate` 批次始终直接显示真实状态。

### 4.2　批次时段和课题可报名性

批次由一个手动开关和两个时间窗决定。规则按每次请求的数据库时刻计算，无需定时任务刷新字段。

|对象|判定顺序与全部分支|触发变化的事件|
|---|---|---|
|报名窗口|开关关 → 已关闭。否则早于开始 → 未开始，开始至结束前 → 开放中，到达结束 → 已截止|管理员开关、修改起止时间、时间自然推进。重开仍需在窗口内|
|审核窗口|早于审核开始 → 未开始，窗口中 → 可审核，到达审核结束 → 已结束|调整时段或时间推进。先报名后审核默认强制，两窗须顺序衔接，可相接或留间隔|
|课题存续|发布即 `Published`。主指导在当前录取为零时可编辑并保持已发布，或撤回到 `Withdrawn` 终态；提前关闭写入 `ClosedAt/ClosedBy` 但仍保持 `Published`|发布、编辑、撤回、提前关闭。无草稿和重新发布旧记录的入口；提前关闭不撤销课题|
|展示状态|依次判定已撤回、提前停止受理、已满、批次未开放或已关闭或已截止、可报名。详情同时列出时间和余量|最后一个名额被录取即已满。退出或更正后重算。`ClosedAt` 只阻止新报名，原待审仍可审核|
|学生归属|无当前归属 → 审核通过后有归属 → 教师办理退出或管理员更正后无当前归属；退出后可报名其他开放课题|「我的毕设」只查本人当前有效归属并显示退出/更正历史提示，历史记录见「我的报名」。未匹配、已退出和已更正使用不同提示|

个人能否提交还须叠加 §2 的志愿、重复和有效录取校验，以及未公布结果批次的禁报规则。“可报名”描述课题对外状态，个人不可操作时显示具体原因。

### 4.3　联合指导邀请

```mermaid
stateDiagram-v2
  state "待响应" as Waiting
  state "已接受" as Accepted
  state "已拒绝" as Declined
  state "已取消" as Cancelled
  state "已结束" as Ended
  [*] --> Waiting : 主指导邀请有效教师
  Waiting --> Accepted : 被邀人接受
  Waiting --> Declined : 被邀人拒绝
  Waiting --> Cancelled : 课题撤回
  Accepted --> Ended : 本人退出、主指导移除或移交主指导
  Declined --> [*]
  Cancelled --> [*]
  Ended --> [*]
```

- 仅在已发布课题上邀请。不能自邀、重复邀请待响应者或现有联指。已拒绝后可另建新邀请，原记录保留。
- 只有当前被邀人可响应，接受时复核双方身份及课题状态。响应前仅展示本人的邀请摘要，不能查该题名单或打开管理详情。响应竞态只允许一次成功。
- `Accepted` 仅在三种已实现动作下转 `Ended`：联指本人退出（`LeaveJoint`）、主指导移除（`RemoveJoint`）、现任主指导向该联指移交（`TransferLead`）。结束时写 `EndedAt/EndedBy/EndReason`，保留原 `HandledAt` 与 `SentAt`。
- 主指导移交在同一事务结束接任者的联指邀请、替换 `Topic.LeadId` 并写 `LeadTransferHistory`；旧主指导失去专属权且不自动转为联指。撤回课题保留已接受记录以查历史并禁止继续写。

### 4.4　账号和会话

新建账号默认要求首次改密。匿名用户凭正确密码登录后建立 `__Host-Graduation` Cookie 会话，Cookie 设置 `Secure`、`HttpOnly`、`SameSite=Lax`，30 分钟滑动过期。票据超时后需要重新登录。登出、账号停用、改密或重置密码递增 `SessionVersion`，使既有会话失效。停用保留历史关联。角色或权限点停用后不再提供权限，改权后下一个受保护请求重新计算 `dbo.EffectivePermission` 并集；停用或授权变化不更改报名状态、主指导字段和历史办理人。

<a id="late"></a>

### 4.5　个人补报与正常报名的衔接

学生错过整轮报名时，教务可以单独受理，无需重开整个批次。普通提交仍由 `SubmitApplication` 校验时间。补报申请存放在 `LateRequest` 中，只有批准后才会产生 `Application` 记录。待审批和已过期的申请均没有审批决定，查询时根据截止时间和公布状态区分两者。

|阶段|规则与处理|
|---|---|
|申请|报名已截止，审核已开始且未结束，结果未公布。本人在该学年没有任何报名记录，含撤回、退出与被拒记录。每人每批次仅一次，确认后不可更换课题。提交原因和个人陈述分别保存。|
|待审批|申请不会占用名额，也不会出现在教师名单或正式报名统计中。按申请时的审核结束时间与当前审核结束时间中较早者判定截止。过期不生成报名。|
|批准|在同一写事务内重新校验权限、申请版本、学生有效资格、批次、课题、实际名额和跨批次有效录取。批准后将个人陈述写入一条 `Pending`，关联申请并记录审批人。补报原因不进入教师名单。|
|驳回|记录教务反馈、审批人及时间，学生可以查询驳回原因。驳回不会生成报名，不能重复申请。|
|教师审核|沿用图 6-1 的审核、唯一录取、名额、退出与恢复规则。补报已批准只表明报名已受理，录取结论仍按对应批次的公布规则展示。|

`LateRequestsController → ILateRequestStore → SqlLateRequestStore` 调用 [108 脚本](../database/108-late-applications.sql)里的 `LateRead`、`LateSubmit`、`LateDecide`。教务批准时调用 `LateEligibility` 核对真实余量。统一公布前，学生端不根据隐藏的录取结果筛掉课题，避免从补报入口推知录取情况。审批和正常审核共用事务写锁，旧表单冲突返回 409。审计日志使用 `late.submit`、`late.accept`、`late.decline`，不记录补报原因正文。

<a id="permissions"></a>

## 5　认证、RBAC0 与数据边界

### 5.1　初始角色—权限矩阵

初始脚本创建 26 个权限点，后续迁移增加 8 个。新建数据库共 **34 个权限点**。每个反引号中的权限码独立落库，同格列出表示初始分配相同。`✓` 表示初始授予，`—` 表示不授予，其他文字指持有权限后仍需满足的资源条件。权限码绑定业务动作，访问控制按权限码和资源关系判定。未授予的动作默认拒绝。

|权限码|学生|教师|管理员|功能及作用域|
|---|:---:|:---:|:---:|---|
|`account.self`|本人|本人|本人|改密。登录允许匿名，已登录者始终可登出|
|`user.read`、`user.create`、`user.disable`、`user.enable`、`user.reset`|—|—|✓|用户检索、新建、停用、恢复启用、重置|
|`role.manage`|—|—|✓|角色列表、新增、改名、启停|
|`role.grant`|—|—|✓|查看可选权限点并保存角色权限集合|
|`user.grant`|—|—|✓|查看角色选项并保存用户角色集合。批量导入还需 `user.create`|
|`batch.manage`|—|—|✓|管理批次、志愿、两个时段和空批次删除|
|`topic.publish`|—|本人任主指导|—|有教师资料|
|`topic.edit`、`topic.withdraw`|—|主指导|—|必须当前无录取；撤回会联动关闭待审和待响应邀请|
|`topic.catalog`|✓|—|✓|课题公开字段及聚合数据，不含名单|
|`topic.participating`|—|本题|—|仅自己主导或已接受联指的课题|
|`application.submit`、`application.withdraw`、`application.mine`|本人|—|—|必须有学生资料|
|`roster.read`|—|本题|—|本题报名全状态及学生资料|
|`review.approve`、`review.reject`|—|本题|—|主指导和已接受邀请的联指均可审核本题的待审报名|
|`exit.record`|—|本题|—|主指导和已接受邀请的联指均可办理已录取学生的退出|
|`invite.send`|—|主指导|—|含该课题的教师候选检索|
|`invite.respond`|—|被邀人|—|本人邀请收件与响应|
|`result.mine`|本人|—|—|自己当前归属|
|`result.advisees`|—|本题|—|按课题标识主指导或联指|

下列权限在首次执行对应迁移时分配。管理员后续可以调整角色授权。

|权限码|初始角色|功能及实际边界|
|---|---|---|
|`permission.manage`|管理员|`/permissions` 维护权限点说明、启停与版本；停用最后一个可用维护入口会被 `PermissionSave` 拒绝|
|`favorite.manage`|学生|收藏已发布课题、取消收藏、查看本人清单；重复收藏幂等，不占志愿|
|`admission.correct`|管理员|`/admissions` 对当前 `Approved` 作留痕更正；不能操作教师退出或学生撤回|
|`audit.read`|管理员|`/audit-log` 按操作者、时间、动作和对象查询已接入日志|
|`exit.read`|管理员|`/exit-history` 只读检索退出办理人、时间、课题和理由|
|`result.publish`|管理员|`/results` 设置 `Immediate/AfterReview` 并公布结果；仅审核结束且未公布的 `AfterReview` 批次可公布|
|`statistics.read`|管理员|`/statistics` 查看四项统计与未匹配名单，并从 `/statistics/export` 导出 XLSX|
|`late.review`|管理员|个人补报审批。仅教务审批人可查看全体申请与漏报原因，不得审批本人申请。学生凭 `application.submit` 提交并查询本人记录。|

- **授权链**为 `Account → UserRole → Role → RolePermission → Permission`。角色无继承、互斥或层级，也没有用户直接授权捷径。`Permission.Enabled` 与 `Role.Enabled` 同时为真时授权才进入 `dbo.EffectivePermission`；`Permission` 另有 `RV` 防止并发覆盖。
- `PermissionHandler` 每次受保护请求按会话账号编号查询启用账号、`MustChangePassword = 0`、会话版本与 `dbo.EffectivePermission`，不信任 Cookie 中缓存的角色或权限清单。新增“批次助理”并授予 `account.self`、`batch.manage` 后即可访问批次页，撤权随下一次请求生效，无需改代码、重编译或重启。
- 主指导专属操作再比对 `Topic.LeadId`。已接受邀请的联指与主指导均可查看报名名单、审核报名和办理退出。管理员没有跨课题审核特权。即使账号兼有教师与学生资料，服务端仍禁止其办理本人退出。`PermissionSave` 在停用权限时检查 `role.grant` 与 `permission.manage` 可用入口，`RoleSave`、`SaveRolePermissions`、`SaveUserRoles` 也调用 `RoleEnsureGrantAccess` 防止误关最后一个授权维护入口。

### 5.2　服务端逐次执行的资源规则

|入口|权威过滤条件|拒绝方式与防泄漏要求|
|---|---|---|
|课题列表、详情、筛选选项、总数|持有 `topic.participating` 且有教师资料时，限定 `LeadId = 本人` 或存在本题本人 `Accepted` 邀请。持有 `topic.catalog` 的普通目录用户可看已发布课题，管理批次者另可查撤回历史|教师账号即使兼有目录权限，课题浏览仍取参与范围。先限范围再搜索、统计和分页。详情越界返回 403，不回传对方字段|
|报名名单、审核、退出、指导结果|从数据库按报名编号关联课题，校验路径课题号相符，再校验当前指导关系。名单、审核、退出与指导结果复用 `TopicScope`/`ReviewTarget`|不能凭表单内的课题号、教师编号、角色名放行。对无权访问或无法定位的管理对象统一返回 403，不提示真实所有者|
|学生报名、PDF 与结果|从登录账号解析 `Student.UserId`，只查本人记录；PDF 只允许本人或本题指导教师通过随机键读取，文件存于站点静态目录外|学生标识始终取会话，伪造另一个学生编号无效，不回显其他学生的陈述或去向。失效原因不暴露录取方的报名编号。未公布结果按 §4.1 隐藏|
|邀请检索、响应、移除与移交|主指导先通过 `InvitationTopic` 与 `LeadId` 校验，候选只返回启用且具响应资格的教师；收件箱限定 `InviteeId = 本人`|待响应邀请不产生指导权。移除/移交只允许现任主指导，旧页面提交由过程按当前关系与 RV 重验。第三人即使知道邀请编号也不得响应|
|权限点、角色与用户授权|`PermissionList/PermissionSave` 要求 `permission.manage`；角色、权限集合和用户角色分别按 `role.manage`、`role.grant`、`user.grant` 校验 RV|不能通过停用权限点或角色绕过授权；最后一个 `role.grant` 与 `permission.manage` 入口受保护|
|录取更正、统一公布、退出查询、统计与导出|分别要求 `admission.correct`、`result.publish`、`exit.read`、`statistics.read`；写动作取得写锁后重查会话、权限、对象与版本；导出重新读取当前会话与学年|管理员权限不自动扩展为教师审核权。导出只含学号、姓名、专业三列，用户输入按文本写入 OOXML，不解释为公式|
|收藏与个人清单|`favorite.manage` 只允许本人收藏已发布课题；列表仅返回 `StudentId = 本人` 的记录|重复收藏幂等，取消不影响报名；已撤回题在个人清单只读显示，不能新增收藏|
|写请求|MVC 在入口校验权限，写过程取得 `Graduation.Write.v1` 排他锁后复核账号、会话版本、有效权限、关系、当前状态和 RV|无权限先拒绝，之后才报告对象状态冲突。请求提交到执行之间被撤权时同样拒绝；失败不产生部分写入|

判定数据范围只使用权限码、身份资料与业务关系，代码中禁止比较角色名称或固定角色编号。兼任多角色不放宽教师课题范围。学生本人历史、收到的邀请属于本人的专门视图，不能从这些视图跳到未授权的教师数据。无权管理的接口即使从地址栏或直接 HTTP 请求进入也执行相同检查。

### 5.3　会话、密码和输入安全

1. 使用 ASP.NET Core Cookie 认证，Cookie 名 `__Host-Graduation`，设置 `Secure`、`HttpOnly`、`SameSite=Lax`，30 分钟滑动过期。票据只携带账号编号和安全版本，不长期缓存授权清单。每次验证检查启用状态及 `SessionVersion`。登出、改密、重置、停用递增版本，使旧票据不可重用；本项目接受同一账号其他会话同时失效。
2. 使用 ASP.NET Core Identity 的 `PasswordHasher<Account>` 生成随机盐哈希并按其格式验证。正式密码至少 8 个字符，最多 128 个字符。页面建议组合字母与数字，服务端核对旧密码、两次新密码及新旧密码差异。新初始化的本机 Demo 种子账号使用六位临时密码，校验时必须匹配账号散列且处于强制改密状态。首次登录只能改密或登出。单个新建、批量导入及重置密码均为每人生成独立的随机临时密码。单个操作仅在成功页展示，批量操作仅在本次成功页提供密码表下载。密码、完整票据和连接串不落日志。凭据错误统一提示“账号或密码不正确”，触发限流时提示稍后重试；限流只统计失败：账号连续失败 5 次或同一规范化来源地址失败 30 次后，五分钟窗口内阻断，成功登录不消耗失败额度并清除该账号连续失败，账号键去首尾空白且不区分大小写。
3. 全局启用 `AutoValidateAntiforgeryToken`，所有变更用 POST，登录和登出也适用；GET 无副作用。表单字段白名单绑定，Razor 默认编码用户文本，禁止将陈述直接输出为 HTML。数据库调用传类型化参数，排序键限定白名单，检索文本按字面处理通配符。PDF 附件可空，校验 PDF 文件头、长度上限与内容类型，使用随机键保存在静态目录外，失败时清理暂存文件。XLSX 由共享框架生成，使用 OOXML `inlineStr` 文本单元格。
4. 用户、角色和权限点停用保留关联历史。保存角色或权限前检查仍有可用授权维护入口，避免最后一个 `role.grant` 或 `permission.manage` 被误关；权限停用还受 RV 乐观并发保护。停用主指导前显示所涉课题，历史记录与主指导外键不清空。授权维护者可通过恢复启用处理误停。
5. 全局响应设置 `Cache-Control: no-store`，错误页不显示堆栈或 SQL 文本。Web 进程使用仅能执行指定过程的数据库身份；建库和维护另用相应权限账号。连接凭据只由环境变量或本机受限文件提供，仓库只保存无密占位结构。

<a id="database"></a>

## 6　SQL Server 数据设计

<a id="chen-er"></a>

### 核心业务的 Chen E-R 图

矩形表示实体，菱形表示联系，椭圆表示属性，下划线标出实体的主键。连线旁的 `1`、`M`、`N` 表示最大基数，`M` 和 `N` 都表示多。是否允许暂时没有关联，见下文说明。两图中的学生、教师指向同一组实体。图中仅列核心属性，完整字段和外键见 §6.1。

#### 图 6-1　报名与录取

![报名与录取的 Chen E-R 图，学生提交报名记录，每份记录对应一个课题，由指导教师审核](chen-er-admission.png)

**为什么把报名记录画成实体？** 一名学生能报多个课题，一个课题也能收到多名学生的申请。每次申请都有自己的编号、个人陈述和审核状态，发生更正时还需要追溯到具体申请。因此系统以 `Application` 保存每份报名，将学生和课题之间的多对多联系拆成两个一对多联系。

| 联系 | 业务含义 | 数据库实现 |
|---|---|---|
| 学生提交报名，报名对应课题 | 每份报名只属于一名学生和一个课题。同一学生对同一课题只能有一份报名 | `Application.StudentId`、`TopicId` 均非空，二者组成唯一键 |
| 批次包含课题，教师担任主指导 | 每个课题属于一个批次，有一名主指导。批次可以包含多个课题，一名教师可以指导多个课题 | `Topic.BatchId`、`LeadId` 均非空，联合指导另由 `Invitation` 维护 |
| 教师审核报名 | 一名教师可以审核多份报名。待审核时尚无审核人，每份报名至多记录一名审核人 | `Application.ReviewedBy` 允许为空，审核时另校验指导关系 |
| 更正记录对应报名 | 每条更正只针对一份报名。一份报名可以没有更正，最多有一条更正记录 | `AdmissionCorrection.ApplicationId` 是非空且唯一的外键 |

**为什么能多报却不能多录？** 报名数量和有效录取数量是两项约束。`UX_Application_CurrentApproval` 只对 `State = 'Approved'` 的学生编号实施唯一性检查。审核事务还会核对课题剩余名额，录取后让该生其他待审志愿失效。详见 §7.2 和 §7.3。

#### 图 6-2　账号与授权

![账号与授权的 Chen E-R 图，账号分配角色，角色获得权限，账号关联师生资料并产生日志](chen-er-access.png)

**为什么将分配和授予画成联系？** 一个账号可以拥有多个角色，多个角色也能共享同一权限。管理员只需给教师角色授予一次审核权限，再将该角色分配给教师账号。两项联系各由一张关联表保存。

| 联系 | 最大基数与可选性 | 数据库实现 |
|---|---|---|
| 账号分配角色 | 多对多，一个账号可以有多个角色，同一角色可以分给多个账号 | `UserRole(UserId, RoleId)` 以两个外键组成联合主键 |
| 角色获得权限 | 多对多，一个角色可以拥有多个权限点，同一权限点可以授予多个角色 | `RolePermission(RoleId, PermissionCode)` 以两个外键组成联合主键 |
| 账号对应教师、学生资料 | 两个独立的一对一联系。账号可以没有师生资料，也可以各有一份。每份资料必须对应一个账号 | 图中教师编号、学生编号分别是 `Teacher.UserId` 和 `Student.UserId`，既是主键，也引用 `Account.Id`。工号、学号各自唯一 |
| 账号产生日志 | 一个账号可产生多条日志，每条日志必须有一名操作者 | `AuditLog.OperatorId` 引用 `Account.Id` |

角色决定账号是否拥有审核权限，教师与课题的指导关系决定可以审核哪些报名。两项检查都通过，系统才允许审核。详见 §5.2。

### 6.1　建表顺序与字段字典

采用 `dbo` 架构。`Id` 为 `bigint IDENTITY` 主键，凡引用它的编号同为 `bigint`。`文本(n)` 代表 `nvarchar(n)`，时间为 UTC `datetime2(3)`（窗口比较用 `datetime2(7)` 的系统 UTC 时刻），布尔为 `bit`。`?` 允许空值，其余均为 `NOT NULL`。`RV` 为 `rowversion`，用于检测旧表单和并发覆盖。业务外键默认 `NO ACTION`，只允许通过明确业务状态转换更新，不物理删除历史报名、邀请或课题。编号、学号、工号和不可变业务键创建后禁止通过普通编辑改写。

|表|列与键|约束及用途|
|---|---|---|
|Account|Id，Login 文本(64)，DisplayName 文本(80)，PasswordHash 文本(512)，Enabled 布尔，MustChangePassword 布尔，SessionVersion int，RV|Login 去空白并按不区分大小写的规则唯一。安全版本初值 1|
|Role|Id，Name 文本(64)，Enabled 布尔，RV|Name 唯一，停用保留关联|
|Permission|Code varchar(64) 主键，Label 文本(80)，Enabled 布尔，RV|Code 为二进制排序规则；按 §5.1 初始化 26 个基线点与 8 个扩展点，不把授权清单写入控制器|
|UserRole|UserId → Account，RoleId → Role|联合主键 (UserId, RoleId)，另建 (RoleId, UserId) 索引|
|RolePermission|RoleId → Role，PermissionCode → Permission.Code|联合主键 (RoleId, PermissionCode)，码与主表同类型|
|Major|Id，Name 文本(80)|名称唯一，种子提供专业选项|
|Student|UserId 主键 → Account，StudentNo 文本(32)，MajorId → Major|学号唯一。停用账号不释放学号|
|Teacher|UserId 主键 → Account，EmployeeNo 文本(32)|工号唯一，姓名从 Account 读取|
|Batch|Id，SchoolYear smallint，RegStart、RegEnd、ReviewStart、ReviewEnd 时间，RegistrationEnabled 布尔，WishLimit int，ResultMode varchar(16)，ResultsPublishedAt 时间?，ResultsPublishedBy → Account?，RV|SchoolYear 唯一，存起始年，建一条记录代表一个学年。两组起点分别早于终点，WishLimit ≥ 1。ResultMode 只取 Immediate/AfterReview；已公布时必须为 AfterReview 且有公布人。新建默认关闭|
|Topic|Id，BatchId → Batch，LeadId → Teacher.UserId，Title 文本(120)，Summary 文本(2000)，Requirements 文本(1000)，Quota int，State varchar(16)，PublishedAt 时间，WithdrawnAt 时间?，WithdrawnBy → Teacher.UserId?，WithdrawReason 文本(500)?，ClosedAt 时间?，ClosedBy → Teacher.UserId?，RV|Quota > 0。主指导为单个非空外键。State 仅 Published、Withdrawn；撤回三字段成组，ClosedAt/ClosedBy 成组且关闭不早于发布|
|TopicMajor|TopicId → Topic，MajorId → Major|联合主键 (TopicId, MajorId)，反向索引 (MajorId, TopicId)。发布与编辑事务检查至少一行|
|Invitation|Id，TopicId → Topic，InviterId、InviteeId → Teacher.UserId，State varchar(16)，SentAt 时间，HandledAt 时间?，EndedAt 时间?，EndedBy → Teacher.UserId?，EndReason 文本(500)?，RV|InviterId ≠ InviteeId。Waiting 时 HandledAt 为空；Accepted、Declined、Cancelled、Ended 时 HandledAt 必填。Ended 时结束三字段必填且 EndedAt ≥ HandledAt，其余状态为空|
|Application|Id，TopicId → Topic，StudentId → Student.UserId，Statement 文本(2000)，State varchar(16)，SubmittedAt 时间，WithdrawnAt 时间?，ReviewedBy → Teacher.UserId?，ReviewedAt 时间?，RejectReason 文本(500)?，ClosedAt 时间?，CloseCode varchar(24)?，CloseReason 文本(80)?，TriggerId → Application.Id?，ApprovedAt 时间?，ExitedBy → Teacher.UserId?，ExitedAt 时间?，ExitReason 文本(500)?，PdfKey uniqueidentifier?，CorrectedBy → Account?，CorrectedAt 时间?，CorrectionReason 文本(500)?，RV|唯一键 (StudentId, TopicId) 跨全部状态。State 只取 §4.1 的七个英文值，事件列由 CHECK 约束成组校验|
|Favorite|StudentId → Student.UserId，TopicId → Topic.Id，CreatedAt 时间|联合主键 (StudentId, TopicId)，重复收藏幂等；按学生和创建时间建索引|
|AdmissionCorrection|Id，ApplicationId → Application，OriginalState varchar(16)，OriginalApprovedAt 时间，CorrectedBy → Account，CorrectedAt 时间，Reason 文本(500)|ApplicationId 唯一，OriginalState 必须为 Approved，CorrectedAt ≥ OriginalApprovedAt，Reason 去空白后非空|
|LeadTransferHistory|Id，TopicId → Topic，PreviousLeadId、NewLeadId → Teacher.UserId，TransferredAt 时间|前后主指导必须不同；按课题和移交时间建索引|
|LateRequest|Id，StudentId → Student.UserId，BatchId → Batch，TopicId → Topic，Reason 文本(500)，Statement 文本(2000)，RequestedAt、Deadline 时间(7)，Decision?，DecidedBy? → Account，DecidedAt? 时间(7)，Feedback? 文本(500)，ApplicationId? → Application，RV|学生与批次联合唯一。未决定时无审批人及报名编号。批准后关联正式报名，驳回时必须有反馈。|
|AuditLog|Id，OperatorId → Account，OccurredAt 时间，ActionCode varchar(32)，ObjectType varchar(24)，ObjectId bigint|只追加；按时间和对象建索引，保存已接入关键动作的操作者与对象编号|

`SaveUserRoles` 与 `SaveRolePermissions` 替换集合时在同一事务检查主体 RV，并更新主体行使 RV 前进，防止两个管理员互相覆盖。`PermissionSave` 检查 `Permission.RV`，并阻止停用最后一个可用的 `permission.manage` 入口；角色、权限集合和用户角色保存还会调用 `RoleEnsureGrantAccess` 保护最后一个 `role.grant` 入口。`TopicMajor` 的更新同样带动 `Topic.RV` 变化。字段先去首尾空白再校验必填、长度和整数范围，SQL 对必填文本加非空白检查。角色、权限点和用户可停用，业务单据只能执行有定义的状态转换。

### 6.2　报名事件列与不变量

以下各列允许物理空值，按状态用 `CHECK` 显式检查 `IS NULL` 和 `IS NOT NULL`。`CK_App_State`、`CK_App_Withdraw`、`CK_App_Review`、`CK_App_RejectReason`、`CK_App_Approval`、`CK_App_Close`、`CK_App_Exit` 与 `CK_App_Correction` 共同保证事件列与状态一致。提交时间、陈述、可选 PDF 键等公共列始终保留。

|状态|必须存在|额外限制|
|---|---|---|
|Pending|无事件列|所有事件列为空|
|Withdrawn|WithdrawnAt 时间|撤回人固定为 StudentId|
|Rejected|ReviewedBy → Teacher.UserId，ReviewedAt 时间|可填 RejectReason 文本(500)，不得写 ApprovedAt|
|Invalidated|ClosedAt 时间，CloseCode varchar(24)，CloseReason 文本(80)|原因码与 §4.1 文案成对校验。仅 OTHER_ACCEPTED 必填 TriggerId → Application.Id，且不能指向自身|
|Approved|ReviewedBy、ReviewedAt、ApprovedAt 时间|ApprovedAt 等于 ReviewedAt，退出和更正列为空|
|Exited|完整保留 Approved 的三列，另填 ExitedBy → Teacher.UserId、ExitedAt 时间、ExitReason 文本(500)|退出时间不早于通过时间，理由去空白后非空；更正列为空|
|Corrected|完整保留 Approved 的三列，另填 CorrectedBy → Account、CorrectedAt 时间、CorrectionReason 文本(500)|更正时间不早于通过时间，理由去空白后非空；退出列为空；同时存在唯一 `AdmissionCorrection` 行，保存 OriginalState、OriginalApprovedAt、更正人和原因|

写入时，触发录取与失效志愿必须属于同一名学生的不同课题。退出或更正时，[RestoreInvalidatedWishes](../database/070-record-exit.sql#L3) 通过 `TriggerId` 找到本次录取导致的失效志愿。恢复为 `Pending` 的记录会清空 `TriggerId`、`ClosedAt`、`CloseCode` 和 `CloseReason`。未满足恢复条件的记录继续保留失效原因及关联编号。原录取记录保留审核人和通过时间。

### 6.3　索引与查询口径

|索引或投影|键或定义|作用|
|---|---|---|
|UX_Application_CurrentApproval|对 `StudentId` 建唯一非聚集筛选索引，条件 `State = 'Approved'`|同一学生不能同时拥有两条有效录取。退出或更正保留原通过时间|
|UQ_App_StudentTopic|`(StudentId, TopicId)` 唯一约束|同生同题跨全部历史状态仅一行|
|UQ_Late_StudentBatch|`(StudentId, BatchId)` 唯一约束|每名学生在同一批次最多申请一次个人补报，驳回后仍保留原记录|
|UX_Invitation_Live|对 `(TopicId, InviteeId)` 建唯一筛选索引，条件 `State IN ('Waiting','Accepted')`|同题同人至多一条有效邀请或联指关系；Declined、Cancelled、Ended 允许另邀|
|UQ_AdmissionCorrection_Application|`ApplicationId` 唯一约束|同一报名至多一条异常更正记录|
|IX_App_TopicState|`(TopicId, State, SubmittedAt, Id)`，包含 StudentId|报名名单分页、计数与满额判断|
|IX_App_StudentState|`(StudentId, State, TopicId)`，包含 SubmittedAt|个人列表、联查批次算志愿、R5 全部待审更新|
|IX_Topic_Batch、IX_Topic_Lead|`(BatchId, State, Id)` 和 `(LeadId, State, Id)`|课题目录的批次筛选及主指导范围|
|IX_Invitation_Inbox|`(InviteeId, State, TopicId)`|邀请收件与联指范围|
|IX_Favorite_StudentCreated、IX_LeadTransferHistory_Topic|`(StudentId, CreatedAt DESC, TopicId DESC)` 与 `(TopicId, TransferredAt DESC, Id DESC)`|个人收藏与主指导移交历史|
|IX_AuditLog_OccurredAt、IX_AuditLog_Object|`(OccurredAt DESC, Id DESC)` 与 `(ObjectType, ObjectId, OccurredAt DESC, Id DESC)`|操作日志按时间和对象检索|
|IX_UserRole_RoleId_UserId、IX_TopicMajor_Major|`(RoleId, UserId)` 与 `(MajorId, TopicId)`|反向授权、专业筛选|
|TopicCounts、TopicScope、CatalogTopics|先按课题聚合 `Pending`/`Approved`，再联查目录；主指导和联指关系以存在性判断过滤|多专业、多教师不会重复累计人数。无报名按 0 处理，结果排序追加 Id 保证分页稳定|

计数直接来自 `Application`，不维护“已满”标记、剩余名额缓存或第二份录取表。数据库脚本创建筛选索引时统一设置 SQL Server 所需会话选项，并由部署测试实际插入冲突数据验证唯一性。`BatchWindowState` 返回报名/审核窗口状态，`TopicCounts` 以当前 `Pending` 与 `Approved` 计算已报名和已通过人数；`Corrected`、`Exited` 不占当前名额，这些历史记录不参与有效录取唯一索引。

<a id="transactions"></a>

## 7　写事务、并发和恢复

### 7.1　统一写入协议

所有关键**变更**经指定存储过程进入同一数据库的短事务。所有业务写过程先获取同一个事务级应用锁，再读取决定成败的数据。这个选择使报名、审核、退出、更正、结果公布、改额、批次调整和撤权按确定顺序生效。代价是写请求排队，历史数据见[性能与可靠性](testing.md#quality)。读取页面、密码哈希计算、表单确认均不占用这把锁。

1. MVC 先验证身份、权限与输入。数据库过程启用 `XACT_ABORT`，按 `READ COMMITTED` 开启事务。在任何业务表访问前调用 `sys.sp_getapplock`，资源名固定 `Graduation.Write.v1`，模式 `Exclusive`，所有者 `Transaction`，数据库主体统一，超时 3000 ms。
2. 只在返回码非负时继续。负值、死锁、异常或任一前置条件失败均显式回滚仍存在的事务，不带锁失败后继续写。取锁后复核账号启用、安全版本、权限码、对象关系和所需 RV，再取本次数据库时刻。窗口以此时刻判定，排队跨过截止点的请求拒绝。
3. 以原状态和版本为写入条件。预期单行的变更影响行数必须为 1，联动批量更新可以为 0。完成全部副作用后一次提交，事务结束自动释放锁，提交前不得向浏览器发送成功结果。
4. Web 数据库账号仅有对外过程的执行权，无基表增删改权，不能自行重置锁名或修改状态。应用锁需要所有写入路径共同遵守，种子与维护脚本仅在隔离的空库或停止服务后使用。复合读取过程在同一一致性快照中完成，建库开启快照隔离，读取过程显式使用 `SNAPSHOT`；简单登录读取不占写锁。写过程只在取得锁后读取业务数据，不能复用页面读取时的旧快照。
5. 无权限映射为 403，输入或确认无效为 400，业务冲突映射为 409，锁超时、死锁或数据库不可用映射为 503 并提示刷新。若连接在提交时中断，先按本人课题或报名编号重新查询，再决定是否重试。禁止自动重放“通过”“退出”“更正”等命令。

<a id="approval"></a>

### 7.2　录取与志愿恢复

教师只有同时拥有审核权限和当前课题的指导关系，才能录取学生。下表列出两类最容易发生冲突的操作。

|并发场景|第一笔事务提交后|另一笔请求的处理|
|---|---|---|
|两名教师同时录取同一名学生|一份报名通过，其余待审志愿失效|重新核对报名状态和版本，拒绝重复录取|
|两名教师为不同学生分配最后一个名额|一名学生录取，剩余名额为零|拒绝超额录取，另一名学生的报名仍为待审|

遇到过期表单或名额冲突时，页面返回 HTTP 409。刷新报名名单后再决定下一步操作。具体用例见 [X02 和 X03](testing.md#concurrency)。

**办理退出与恢复志愿**　[RecordExit](../database/070-record-exit.sql) 和 [CorrectAdmission](../database/099-admission-correction.sql) 在同一事务内调用 `RestoreInvalidatedWishes`。恢复时按每条失效志愿所属批次的审核期限和公布状态判断。即使课题已提前停止接收新报名，只要仍在发布且符合恢复条件，原有志愿仍能恢复待审。恢复后需要教师重新审核。

**提交报名 `SubmitApplication`**　从登录账号识别学生，按课题反查批次，检查 `Published`、未提前关闭 `ClosedAt IS NULL`、报名开关与数据库 UTC 时刻。若该生存在未公布的 `AfterReview` 有效录取则拒绝。全库检查是否已有 `Approved` 记录，检查同题历史，再联查本批次待审数执行 K01，按 `TopicCounts` 复算剩余名额。所有条件成立才插入 `Pending` 和可选 `PdfKey`，并写 `AuditLog`；数据库唯一键同时拦截重复报名。

**审核通过 [ReviewApprove](../database/065-review-approve.sql)**　从报名反查实际课题和学生。通过 `dbo.ReviewTarget` 验证本题指导关系、路由匹配、账号/会话/权限、审核时段、发布状态、待审版本、学生无有效录取以及本题通过数小于名额。先将目标改为 `Approved` 并写入审核人、审核时间和首次通过时间，再将同一学生除目标之外的**全部 `Pending`** 改为 `Invalidated`，填写关闭时间、触发编号和“已被其他课题录取”。最后写 `AuditLog`，不限制同一批次，不改已撤回、不通过或已失效记录。任何一步失败均由 `CATCH` 执行 `ROLLBACK TRANSACTION`。

**异常更正 `CorrectAdmission`**　管理员取得同一写锁后复核 `admission.correct`、确认标志、1–500 字理由、当前 `Approved` 状态和 RV。同一事务将目标改为 `Corrected`，保留 `ReviewedBy`、`ReviewedAt`、`ApprovedAt`，恢复符合条件的志愿，并插入以 `ApplicationId` 唯一的 `AdmissionCorrection`。重复、过期或并发更正返回冲突，不重复释放名额；更正后学生可在报名期申请新课题。

**为何不会有两个归属**　若两名教师同时通过同一学生的两份报名，先拿到锁的事务完成联动。另一个事务复查时目标已经失效。即使某个实现分支遗漏预查，有效录取唯一索引仍拒绝同时存在两条有效录取。若同时有新报名，先提交的记录被联动关闭，后提交的请求因已有有效录取被拒。

### 7.3　名额控制与其他写入操作

|操作|同一协议内的检查与更新|冲突结果|
|---|---|---|
|提交或通过|分别在各自事务内重算 `TopicCounts` 中该题 `State = 'Approved'` 的人数 a，只允许 `a < Quota` 时执行|两人争最后一席只成功一人。先提交的待审不占位，满额之后的新提交或通过失败|
|编辑、撤回、提前关闭课题|检查主指导、Published、RV 和当前通过数 `a = 0`（关闭报名不要求无人录取）。编辑校验正整数名额和专业；撤回写撤回人、时间、原因，将本题 Pending 转失效、Waiting 邀请转已取消；提前关闭只写 `ClosedAt/ClosedBy`|先录取则编辑和撤回失败。先撤回则审核和接受邀请失败。提前关闭后新报名失败，原待审仍可审核；先改额则按新额复算|
|办理退出 `RecordExit`|复核本题关系、`Approved`、RV、确认标志和非空理由，改为 `Exited`，保留 `ApprovedAt`，恢复符合条件的志愿并写入 `AuditLog`|第二次办理返回冲突。可用名额只增加一次，重新受理还须检查报名窗口|
|异常更正 `CorrectAdmission`|复核 `admission.correct`、`Approved`、RV、确认和理由；同事务写 `Corrected` 与唯一 `AdmissionCorrection`，保留通过时间|重复或并发更正只释放一次名额；恢复符合条件的志愿，不自动录取候补|
|学生撤回、待审修改、审核不通过|锁内核对本人或本题指导关系、原状态和 RV。待审修改限报名窗内，不通过另查审核窗口；均从 `Pending` 单向处理|撤回与通过互斥。审核失败不擅自修改状态|
|邀请、响应、联指退出/移除、主指导移交|创建时核对主指导和候选资格；响应核对被邀人、Waiting、RV 和已发布；联指退出/移除与移交核对当前关系、双方 RV、教师资格，且要求课题仍为 `Published`|一条邀请只能有效响应一次。移交同事务结束接任者邀请、替换 LeadId、写 `LeadTransferHistory`，始终只有一名主指导。课题撤回后 `LeaveJoint`/`RemoveJoint` 对收件箱、旧页面和直接过程调用均拒绝，已接受关系保持不变|
|结果公布、权限与授权、批次、账号|`ResultReleasePublish` 要求 `AfterReview`、审核已结束且未公布；权限点/角色/用户授权检查 RV 与最后维护入口；批次、账号和安全版本变化遵守同一协议|避免旧授权、旧批次或未公布结果被并发写请求绕过；发布不改变审核事实和名额|
|收藏与个人设置|`AddFavorite/RemoveFavorite` 只改本人收藏并保持幂等，不占志愿或名额|重复收藏不产生重复行，已撤回题不再新增收藏|

**容量证明**　初始通过人数为零。只有审核通过使人数加一，增加前在锁内确认小于正整数名额。退出或管理员更正使人数减一，改额时当前通过人数必须为零。逐次提交后都满足 `0 ≤ 已通过人数 ≤ 名额`。跨行上限由这一事务协议和 `ReviewApprove` 锁内复核保证，单行检查只负责名额为正；`Corrected`/`Exited` 不占当前名额，学生可以再次参加审核。

<a id="pages"></a>

## 8　分层、页面与端到端数据流

### 8.1　工程结构与职责

`Graduation.sln` 包含以下五个项目，SQL 文件放入 `database/`。Web 为组合入口，直接注册应用接口与 SQL 实现；没有额外的 `ReviewService`、`IReviewCommands` 或独立后台进程。

|项目|职责|边界|
|---|---|---|
|Graduation.Web|MVC 控制器、Razor 视图、Cookie 认证、`RequiresPermissionAttribute`、防伪、表单绑定、PDF/XLSX 输出、错误页|只从会话取得操作者，调用应用接口，禁止控制器直接写 SQL|
|Graduation.Application|各模块接口与记录，如 `IApplicationStore`、`ITopicStore`、`IRoleStore`、`IUserStore`、`IFavoriteStore`、`IStatisticsStore`|定义输入输出和失败类型，依赖 Domain|
|Graduation.Domain|`Account` 账号记录（Id、Login）|无 HTTP 和 SQL 依赖|
|Graduation.Infrastructure|`SqlApplicationStore`、`SqlTopicStore`、`SqlAccountAuthStore`、`SqlRoleStore`、`SqlUserStore`、`SqlBatchStore`、`SqlFavoriteStore`、`SqlResultReleaseStore`、`SqlAuditLogStore`、`SqlStatisticsStore` 等|用 `Microsoft.Data.SqlClient` 调参数化过程，处理列投影、RV、`GraduationSqlConnection` 连接门禁与 SQL 错误映射|
|Graduation.Tests|默认无库 HTTP/视图/部署计划检查，以及按显式参数运行的 SQL Server 与浏览器验收入口|默认不连接数据库；真实库验收只使用独立 `Graduation_Test` 夹具|

`RosterController` 通过 `IApplicationStore` 调用 `SqlApplicationStore`，后者只调用一个 `dbo.ReviewApprove` 过程，不把录取、关闭其他志愿和更改余量拆成多个可分别提交的调用。`TopicScope`、`ReviewTarget`、`InvitationTopic`、`TopicCounts` 与 `dbo.EffectivePermission` 是共享数据库定义，避免名单、详情和指导结果出现不同口径。

Web 层共享 `RowVersion` 把 16 位十六进制表单版本解析为 8 字节 `rowversion`（报名表单的 8 字节 Base64 绑定保持原语义），`ApplicationHttpStatus` 统一把 `ApplicationFailure` 的无效输入、越权、业务冲突和不可用映射为 400/403/409/503。

<a id="routes"></a>

### 8.2　页面和 MVC 操作清单

下表 `GET` 返回页面或局部视图，`POST` 执行单项变更。`{t}`、`{a}`、`{i}` 分别表示课题、报名、邀请编号，`{id}` 指所在模块主体编号。并列路径后缀各为独立动作。所有页面都按 §5 入口授权，只有登录页匿名可访问；根路径 `/` 重定向 `/workspace`。

|页面|读取与变更路由|输入、显示与操作限制|
|---|---|---|
|P01 登录与账号|GET/POST `/login`、`/account/password`，POST `/logout`，GET `/workspace`|按权限展示工作区，三点菜单提供改密和退出。改密需旧密码和两次新密码。首次改密限制见 §5.3|
|P02 用户管理|GET `/users`、`/users/new`，POST `/users`、`/users/{id}/disable`、`/users/{id}/enable`、`/users/{id}/reset`|按登录名、姓名、状态查找，显示总数、空态和每页 10/20/50 条。停用/启用成功 303 保留 `q`、`enabled`、`page`、`pageSize`。新增时填账号、姓名及所需学号和专业或工号。每个动作单独授权。批量导入流程见 §8.4|
|P03 角色管理|GET `/roles`、`/roles/new`、`/roles/{id}/edit`、`/roles/{id}/permissions`，POST `/roles`、`/roles/{id}/edit`、`/roles/{id}/permissions`|角色名、启停状态、权限码集合和版本。|
|P04 用户授权|GET/POST `/users/{id}/roles`|展示用户和可选角色，保存角色编号集合和版本。|
|P05 批次管理|GET `/batches`、`/batches/new`、`/batches/{id}/edit`，POST `/batches`、`/batches/{id}/edit`、`/batches/{id}/open`、`/batches/{id}/close`、`/batches/{id}/delete`|学年、两组北京时间起止时刻、L、可同时报名份数、开关、版本和空批次删除。默认强制审核开始不早于报名结束；历史冲突保留并逐行提示。保存、开关、删除成功 303 保留筛选分页。|
|P06 课题列表|GET `/topics`|学年、专业、教师、关键词、状态和分页。关键词检索题名与简介，教师包含主指导及已接受联指。按 §5.2 限定可见范围|
|P07 课题详情与提交|GET `/topics/{t}`，POST `/topics/{t}/applications`；GET `/applications/{a}/pdf`|五项发布信息、指导组、时间、人数和资格提示。提交个人陈述及可选 PDF。|
|P08 发布、编辑、撤回与关闭|GET `/topics/new`、`/topics/{t}/edit`、`/topics/{t}/publication`，POST `/topics`、`/topics/{t}/edit`、`/topics/{t}/withdraw`、`/topics/{t}/close`|发布选择批次并填写五项，编辑带版本，撤回传原因和确认，提前关闭只停止新报名。|
|P09 我的报名|GET `/me/applications`，POST `/me/applications/{a}/statement`、`/me/applications/{a}/withdraw`|学年、课题、状态、提交时间、处理结果、原因和 PDF；开放期可修改待审陈述，待审可确认撤回。|
|P10 本题报名与办理|GET `/topics/{t}/applications`，POST `/topics/{t}/applications/{a}/approve`、`…/reject`、`…/exit`|姓名、学号、专业、陈述、状态、提交时间、处理记录。提交版本，不通过可附理由，退出必须有理由和确认。|
|P11 我的毕设|GET `/me/result`|本人当前课题、主指导、所有已接受联指。无匹配和办理退出后分别显示对应提示。|
|P12 联指管理|GET `/topics/{t}/invitations`、`/topics/{t}/candidates`，POST `/topics/{t}/invitations`、`/topics/{t}/invitations/{i}/transfer`、`…/remove`|工号或姓名搜索候选，显示总数、空态和 10/20/50 分页；邀请发送与移除成功 303 保留候选/进度页的搜索与分页。主指导可移除联指或向有效联指移交；撤回课题后旧页面移除请求被拒。|
|P13 收到的邀请|GET `/me/invitations`，POST `/me/invitations/{i}/accept`、`…/decline`、`…/leave`|本人邀请摘要、版本与联合指导退出动作；时间按北京时间显示。课题撤回后不再提供退出入口，直接调用也被拒。操作完成后重新读取指导范围|
|P14 我指导的学生|GET `/me/advisees`|按学年、课题、本人指导身份、学号或姓名查当前已通过学生。每行显示主指导或联合指导。|
|P15 异常录取更正|GET `/admissions`，POST `/admissions/{id}/correct`|管理员按状态检索当前录取、已更正与历史记录，显示总数、空态与分页；更正成功 303 保留筛选分页，时间标北京时间，二次确认并填写理由。|
|P16 结果公布|GET `/results`，POST `/results/{id}/mode`、`/results/{id}/publish`|管理员按学年筛选并分页查看批次（默认 20，可选 10/20/50，总数、前后页、空态），设置 `Immediate/AfterReview` 并公布；成功 303 保留 `year/page/pageSize`，公布时间标北京时间。|
|P17 权限点维护|GET `/permissions`、`/permissions/new`、`/permissions/{code}/edit`，POST `/permissions`、`/permissions/{code}/edit`|管理员维护权限码说明、启停和版本。|
|P18 操作日志|GET `/audit-log`|管理员按操作者、时间、动作、对象类型和对象编号检索关键操作；支持总数、分页、空态和 `role="status"` 加载节点，时间按北京时间显示。|
|P19 退出记录|GET `/exit-history`|管理员按课题、时间、办理人检索退出记录及理由；支持总数、分页、空态和 `role="status"` 加载节点，时间标北京时间。|
|P20 我的收藏|GET `/me/favorites`，POST `/topics/{id}/favorite`、`/topics/{id}/unfavorite`|学生收藏已发布课题、取消收藏并查看个人清单。|
|P21 全局统计与导出|GET `/statistics`、`/statistics/export`|管理员选择学年，按 `q` 搜索未匹配名单并分页（10/20/50、总数、前后页、空态），查看课题数、报名数、录取率与参与学生；导出按当前学年与 `q` 重新查询完整匹配集生成 XLSX。|
|P22 个人补报|GET `/me/late-applications`，POST `/me/late-applications/{topicId}`|学生按截止时间查看最多五个课题，或从目录进入详情。本人可查看进度、驳回原因及正式报名入口。|
|P23 补报审批|GET `/late-applications`，POST `/late-applications/{id}`|教务审批人核实原因，二次确认批准或填写原因驳回。待审批优先，时间相同时按编号倒序。两页的记录列表均固定每页 10 条。|

**请求约定**　除 P22、P23 的固定分页外，列表支持 `q`、`page`、`pageSize` 和模块筛选项，`pageSize` 仅允许 10/20/50，按范围过滤后返回记录、总数和筛选回显。成功写入使用 303 跳转至相应 GET，保留经校验的筛选分页参数。所有 HTTP 响应全局设置 `Cache-Control: no-store`；表单标签使用 `label for` 与控件显式 `id`/`asp-for` 对应，界面时间固定为北京时间 `yyyy-MM-dd HH:mm` 并标明“北京时间”。禁止从用户输入绑定操作者、审核时间、状态、已通过数。未登录的页面请求跳转登录，未登录写请求返回 401，权限不足 403，表单或防伪校验失败 400，业务冲突 409，数据库暂时不可用 503。所有失败返回可读提示且不写入半成品。

### 8.3　联指审核通过报名的请求流程

1. T02 在 P10 选择甲题 S01 的待审记录。浏览器 POST `/topics/41/applications/205/approve`，携带防伪令牌、`Confirmed=true` 和 16 位十六进制报名 `Version`；筛选参数放在查询串。41 与 205 是示例编号。
2. 请求经过 HTTPS 门禁、Cookie 认证和 `CookieSessionEvents`。`[RequiresPermission("review.approve")]` 在入口要求当前有效权限，`AutoValidateAntiforgeryToken` 校验令牌；`RosterController.Approve` 检查 `confirmed`，从 `CookieSessionEvents.ReadKey(User)` 取得 `SessionKey(UserId, SessionVersion)`，浏览器不能传入操作者编号或人数。
3. [RosterController.Approve](../src/Graduation.Web/Controllers/RosterController.cs#L32) 把路径与 RV 交给 [SqlApplicationStore.ApproveAsync](../src/Graduation.Infrastructure/Applications/SqlApplicationStore.cs#L177)。Infrastructure 建立数据库连接并只调用 `dbo.ReviewApprove`，参数为 `@UserId`、`@SessionVersion`、`@TopicId`、`@ApplicationId`、`@Version`。
4. SQL 过程 `SET XACT_ABORT ON`，以 `READ COMMITTED` 开启事务，在任何业务读取前取得 `Graduation.Write.v1` 排他事务锁（超时 3000 ms，失败抛 51001）。随后 `dbo.ReviewTarget` 从报名反查真实课题、学生与批次，核对路径课题 41、账号启用、首次改密完成、会话版本、`review.approve`、`TopicScope`（主指导或已接受联指）、课题 `Published`、原状态 `Pending` 和 RV。
5. 锁内以 `SYSUTCDATETIME()` 判定审核窗口，确认该生无 `Approved` 记录、`TopicCounts` 中通过数小于 `Quota`。然后更新 205 为 `Approved`，写 `ReviewedBy`、`ReviewedAt`、`ApprovedAt`；把该生其余所有 `Pending`（跨批次）改为 `Invalidated`，写 `OTHER_ACCEPTED`、固定文案和 `TriggerId=205`；最后写 `AuditLog` 的 `review.approve` 并 `COMMIT TRANSACTION`。
6. 若权限/关系失败，`ReviewTarget` 不返回行并抛 51600；状态、版本、窗口、当前录取或名额条件失败分别抛 51601/51602/51504/51507。过程 `CATCH` 执行 `IF XACT_STATE() <> 0 ROLLBACK TRANSACTION` 后重抛，205 的通过、其他记录的失效、名额变化与审计行全部不提交。`SqlApplicationStore` 将 51500/51600/51700 映射 `Forbidden`，将 51501/51603/51701 映射 `Invalid`，其余业务冲突映射为 `ReviewClosed`/`Admitted`/`Full`/`Changed` 等状态，由 `RosterController.Failure` 返回 409；51001 锁超时、死锁或数据库不可用归为 `Unavailable`，返回 503。
7. 成功时控制器返回 303，重定向回筛选后的 P10，`TempData` 显示“审核结果已保存”；提交前不向浏览器发送成功。S01 下次读取 P09 看到乙失效，P11 看到甲；并发失败方得到 409 并刷新，无权限者只得到 403。

### 8.4　批量导入师生

开学建号时，管理员需要一次导入整份师生名单。系统把识别表格、核对资料和写入账号分开处理，避免部分成功后难以判断哪些人已经建号。批量操作只新增账号，不能覆盖旧资料或重置原密码。

| 阶段 | 请求 | 处理规则 |
|---|---|---|
| 下载模板 | GET `/users/import`、`/users/import/template` | `UserCreateOptions` 读取专业清单。模板包含“用户导入”和“填写说明”两张工作表。首行依次为身份、登录名、姓名、学号、专业、工号。编号列采用文本格式。 |
| 上传预览 | POST `/users/import/preview` | 仅收一份不超过 1 MB 的 XLSX，最多 200 人。`UserWorkbook` 限制解压大小并禁用外部 XML 资源，拒绝公式和错误表头。`UserImport.Validate` 按行检查资料和表内重复项，返回错误行号或待确认名单，不写库。 |
| 确认创建 | POST `/users/import/confirm` | 预览数据由 ASP.NET Core Data Protection 加密并校验完整性，绑定操作人和会话版本，15 分钟后失效。重新获取专业与可授角色，核对映射后才创建。 |

**身份与权限**　全部导入接口同时要求 `user.create` 和 `user.grant`。登录名最多 64 个字符，姓名最多 80 个字符，学号和工号各最多 32 个字符。学生必须提供学号和有效专业，教师必须提供工号。另一身份的字段必须留空。系统只匹配已启用且包含 `account.self` 的同名角色“教师”或“学生”，拒绝表格指定管理员角色。双重身份通过单个新建处理。

**写入与失败处理**　`UserImportController` 先逐人生成随机临时密码并计算加盐散列，再由 `SqlUserStore.ImportAsync` 开启外层事务，逐行调用现有 `dbo.UserCreate`。存储过程在写锁内复核操作人权限、角色和唯一性，写入 `Account`、`Teacher` 或 `Student`、`UserRole` 及 `AuditLog`。任一行冲突时整批回滚，提示首个冲突行。连接中断导致提交状态不明时，先查用户列表。无需新增表、权限点或数据库迁移。

**临时密码分发**　新账号首次登录只能改密或退出。数据库只存密码散列，审计只记建号操作。成功页禁止缓存，提供本批临时密码表下载。管理员应私下逐人分发，随后安全删除文件。旧账号密码保持不变。

<a id="ui"></a>

## 9　界面设计规范

页面使用 Razor 共享布局、CSS Grid、Flexbox 和少量原生 JavaScript。表格用于展示结构化业务数据。下表列出桌面和移动端的主要交互约定。

|编号|界面与交互约定|适用页面|
|---|---|---|
|U01|宽度 ≥ 960 px 时工作区采用 84 px 顶栏与 232 px 深色左侧导航。侧栏展示系统名，当前项为紫底白字、黄绿色圆点、字重 600。顶栏显示北京时间日期、头像与姓名。悬停或点按三点菜单可查看修改密码和退出登录，按 Esc 收起。修改密码入口按权限显示|共享布局 `_Layout.cshtml`、`_Navigation.cshtml`、`site.css`、P05、P06|
|U02|宽度 ≤ 959 px 时收起侧栏，以顶栏 `#menu` 菜单键切换展开。筛选项按可用宽度自动换行，宽表在容器内横向滚动，课题目录末列固定在右侧，按 Esc 可关闭菜单；详情返回保留原筛选条件、页码和学年|P06 → P07 → 返回，P10，390×844 窄屏复核|
|U03|页面背景 `#F4F5FA`，内容白底，正文 `#212234`，次要文字 `#62667B`，主操作 `#5944CF` 白字，危险操作 `#B42318`。工作区采用紫色横幅和可点击的数据卡片|样式变量、P02、P08|
|U04|字体栈为 `"Microsoft YaHei", "PingFang SC", sans-serif`。桌面业务页标题 26/36 px、分区标题 18/26 px、正文 14/22 px、辅助文字 12/18 px。标题字重 600，正文 400|共享样式、P07、P11|
|U05|业务卡片内边距 26 px（≤ 600 px 时为 16 px），表单行间距 16 px，相关按钮间距 8 px。普通输入框与按钮最小高度 40 px，圆角 10 px，键盘焦点显示 2 px 轮廓|`site.css`、P03、P05、P08|
|U06|各业务列表按搜索筛选、操作、数据区、分页排列，提供查询、重置、总数、上一页和下一页；默认每页 20 条，可选 10、20、50 条，改筛选回到第 1 页|P02–P06、P09、P10、P12–P14、P17–P21|
|U07|课题目录为 8 列：题名、主指导、面向专业、已报名、已通过/名额、剩余、状态、操作。数字列右对齐，详情链接置末列。已满与截止分别标识|P06、P07|
|U08|**报名状态分阶段展示**。状态标签始终显示文字。待审核用紫色 `#5944CF`，已通过深绿 `#166534`，不通过深红 `#B42318`，失效棕色 `#92400E`，已撤回、已退出和结果尚未公布用灰色 `#62667B`，已更正用紫色 `#6D28D9`。统一公布前，学生端以“结果尚未公布”代替审核结论和因其他课题录取造成的失效，隐藏相应处理时间及原因。公布后显示真实状态及失效原因。教师撤回课题时仍显示“课题已撤回”。|工作区、P09、P10、P11，见下方 U08 说明|
|U09|标签与控件显式关联（`label for` 对应控件 `id` 或 `asp-for`），必填项标星。失焦即校验，出现错误后随输入更新。错误紧贴字段下方并用文字说明，提交失败保留非密码输入|P01、P02–P05、P07、P08、P15、P18、P19、P21|
|U10|列表查询与分页时通过 `role="status"` 节点显示“正在加载…”（操作日志与退出记录均包含该节点），提交中禁用可重复点击的按钮。空列表显示“暂无报名”等对象提示，筛选无结果显示“没有符合条件的记录”和清空筛选入口；错误提供刷新或重试动作|P05、P06、P09、P10、P13、P18、P19、P21|
|U11|停用、重置、撤回、审核通过或不通过、关闭报名、公布结果和撤回课题使用模态确认框，默认聚焦取消；通过提示说明其他待审会失效。退出和异常录取更正先填理由，再在 `<dialog>` 核对对象与释放名额后果，点“确认办理退出”/确认更正才提交。学生页无退出或更正入口|P02、P08–P11、P15|
|U12|时间统一显示为北京时间 `yyyy-MM-dd HH:mm`，界面标明“北京时间”；空值用“—”，未填不通过理由显示“未填写理由”。操作使用“提交报名”“撤回报名”“办理退出”等动宾短语|P05、P09、P10、P14|

**工作区与异常处理**　首页按权限调用现有列表接口。各卡片显示未筛选的总数，课题一览取目录前四条。学生进度展示开放批次中学年最新的一批，教师面板显示收件箱前三条邀请，管理员日程优先展示首屏开放报名的批次。部分查询失败时保留其他入口，以“—”表示无法读取的数量，并提供重新加载链接。

浏览器请求错误页保留 HTTP 状态码。筛选错误可清空条件，失效会话可重新登录，服务异常只为读取请求提供重新加载入口。检测到断网时阻止表单提交并提示保留当前页面。个人陈述显示字数，附件先检查扩展名和大小，服务端继续校验 PDF 内容。

**两处关键页面示意**　以下为 1366 px 宽桌面内容区，省略共用导航。示例对应 §1.2 通过 S01 后的情形。

```text
课题详情 / 甲                                    已满
主指导 T01      联合指导 T02      面向专业 软件工程
已报名 2 人     已通过 1 / 1      剩余 0 人
简介 …          对学生的要求 …
当前名额已满，无法提交新报名。                    [返回列表]

甲 / 报名名单                                    剩余 0 人
[姓名或学号        ] [全部状态 ▾] [查询] [重置]
学号     姓名      专业        状态      个人陈述      操作
S01      林晓      软件工程    已通过    [查看]        [办理退出]
S02      周宁      软件工程    待审核    [查看]        [不通过]
共 2 条                每页 20 条       [上一页] 1 [下一页]
```

**U08 的展示边界**　同一学生的甲、乙两份志愿中，甲通过后，乙会因其他课题已录取而失效。若提前显示乙的失效原因，学生就能从第二份志愿推断出第一份的结果。采用统一公布模式时，以下约定适用于学生端，教师审核名单保留真实业务状态。

- **公布前**　“我的报名”保留提交时间和个人陈述。对受公布限制的记录，按学生可见状态进行查询和筛选，处理时间和理由返回空值。工作区优先提示“本批次结果尚未公布”，“我的毕设”暂不显示课题和导师。涉及待公布录取的再次报名请求提示“结果尚未公布，暂不能再次报名”。
- **公布后**　甲显示“已通过”，乙显示“失效”和“已被其他课题录取”。即时公布模式直接显示审核结果。学生主动撤回和教师撤题不属于审核结论，仍按实际状态展示。
- **实现与验证**　状态文案见 [ApplicationList.States](../src/Graduation.Application/Applications/IApplicationStore.cs#L27)，学生可见状态和筛选见 [MyApplications](../database/099-admission-correction.sql#L239)。[界面回归测试](../tests/Graduation.Tests/ResultReleaseHttpTests.cs#L221) 检查报名列表、毕设结果和再次报名反馈。

## 技术参考

- SQL Server 应用锁的所有者、返回值和释放时机见 [Microsoft Learn · sp_getapplock](https://learn.microsoft.com/sql/relational-databases/system-stored-procedures/sp-getapplock-transact-sql?view=sql-server-ver16)。
- 筛选索引谓词与会话选项见 [Microsoft Learn · CREATE INDEX](https://learn.microsoft.com/sql/t-sql/statements/create-index-transact-sql?view=sql-server-ver16)。
- 身份验证、密码散列和请求校验见 [Cookie 认证](https://learn.microsoft.com/aspnet/core/security/authentication/cookie?view=aspnetcore-10.0)、[PasswordHasher](https://learn.microsoft.com/dotnet/api/microsoft.aspnetcore.identity.passwordhasher-1?view=aspnetcore-10.0)、[防伪令牌](https://learn.microsoft.com/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)。
