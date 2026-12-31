---
name: zongsoft-discussions
description: 在 Zongsoft discussions 仓库中修改、审查或排障论坛领域库、数据映射、MySQL 脚本、站点租户隔离、身份转换、数据服务、Web 控制器、插件产物或 Avalonia 原型时使用；不用于修改 Zongsoft Framework 的通用能力。
---

# Zongsoft Discussions 协作流程

开始工作前阅读 [AGENTS.md](AGENTS.md) 和目标目录就近的说明。

## 定位变更

1. 先判断契约归属：
	- 领域实体与状态：`src/Models`、`src/Fields.cs`。
	- 查询、写入和业务动作：`src/Services`。
	- 租户条件、结果过滤和身份模型：`src/Data`、`src/Security`。
	- 数据结构：`src/Zongsoft.Discussions.mapping` 与 `database`。
	- HTTP 表面：`api/Controllers`、`docs/http`。
	- 插件装配和交付：`src/*.plugin`、`src/*.option`、`src/*.deploy`、对应项目文件。
	- UI 原型：`ui/avalonia`，与后端主解决方案分开处理。
2. 搜索模型属性、映射成员、SQL 列、服务选择字段和控制器动作的全部引用，再确定最窄修改范围。
3. 若需求属于 Zongsoft 通用数据、Web、插件或安全机制，应在 Framework 仓库处理；本仓只承载论坛业务规则及其适配。

## 契约检查

- 实体结构变化：同步检查模型、`.mapping`、[MySQL 脚本](database/Zongsoft.Discussions-mysql.sql)、服务字段选择、API 输入输出和归档模板。
- `UserIdentity` 与 `UserProfile` 的标识类别固定为 `Users.Identifiers.User`，键为 `UserId`；setter 使用类别和键转换校验，无效赋值抛出 `ArgumentException`。
- 身份或权限变化：保持 `UserIdentity.Scheme`、声明转换、`UserChallenger`、插件注册和 `DataValidator` 的站点边界一致。
- 主题或帖子变化：检查审核、隐藏、锁定、置顶、精华、全局主题、回复关系、投票、附件以及论坛/用户统计的联动。
- 内容读写变化：确认内嵌内容与文件路径内容的判定、未审核内容脱敏、附件目录和 `basePath` 选项不会泄露或串站。
- API 变化：优先复用服务层语义；同步检查控制器路由、返回约定和 `docs/http` 示例。
- 插件变化：保持模块名 `Discussions`、插件依赖、挂载路径、打包产物和部署文件相互匹配。

## 构建引用

- 按[中央版本文件](Directory.Packages.props)和各项目的引用条件核对领域库与 Web 插件。在 NuGet 模式下检查两个目标的 `.nuspec`、实际还原版本和依赖下限。本地程序集模式下两个项目均禁用打包。
- [测试项目的中央配置](test/Directory.Packages.props)导入相邻 Framework 的依赖版本。缺少该配置时，单独报告测试未运行的原因，继续验证可独立构建的领域库和 Web 插件。

- 测试的主库 ProjectReference 与解决方案、API 引用使用相同的全局属性；需要本地 Framework 引用或禁用构建打包时，从命令行统一传入，不在测试引用上单独覆盖。

## 验证选择

- 纯文档：检查链接、CRLF 和差异。
- 领域逻辑：构建 `src/Zongsoft.Discussions.csproj`，并对受影响服务使用隔离数据做聚焦验证。
- API：不编写单元测试；构建 `api/Zongsoft.Discussions.Web.csproj`，在本地宿主验证变更路由和授权分支。
- 映射或 SQL：核对 MySQL 表、字段、索引和外键。仅在一次性测试数据库中执行脚本。
- Avalonia：使用 `ui/avalonia/Zongsoft.Discussions.Presentation.sln` 单独构建对应平台项目。

未经明确要求，不运行 Cake 的 `pack`、真实数据库脚本、外部对象存储请求或带真实身份信息的 HTTP 请求。

## 异步服务与内容

- 数据操作、条件/字段验证、授权及生命周期钩子使用 Async 契约；CancellationToken 位于最后，控制器等待标量结果，查询以 IAsyncEnumerable 返回。常用参数前缀支持直接传入令牌。
- 查询过滤器在异步枚举时处理记录，保留分页事件，逐条等待允许读取的外置正文。未审核内容先按身份脱敏；ThreadService 仅在作者或版主权限成立后恢复相应内容，保持 SiteId 限制。
- GetTopmostsAsync 依次读取全局主题与置顶主题，再按既有 Union、ThreadId 降序与数量限制返回数组；GetThreadsAsync 在首查询条件准备后返回原可分页查询对象。
- [Utility.SetContentAsync](src/Utility.cs) 处理正文和文件。未提供正文时保留原类型。长度小于 500 时内嵌，达到 500 时原样写入，包括纯空白文本。等待文件关闭后才保存路径。用 `FileMode.CreateNew` 打开新文件。打开失败时保留已有文件。验证提供程序能拒绝同名写入，并发写入同一路径时必须保证原子新建。新建成功后写入、关闭或登记失败时尝试清理，保留原异常。事务范围内的文件写入失败会使外层事务只能回滚。读取取消向上传播，其余读取失败保持空文本结果。
- [ThreadService](src/Services/ThreadService.cs) 和 [PostService](src/Services/PostService.cs) 新增记录时显式创建事务，`SetContentAsync` 使用当前环境事务。插入零行时直接返回。主题关联正文帖后更新统计，普通回帖由帖子服务更新统计，最后等待 `CommitAsync`。
- 帖子更新、消息新增和更新，以及 [FeedbackService](src/Services/FeedbackService.cs) 的 `Insert`、`Update`、`Upsert` 共用 `Utility.SaveContentAsync`。只有外置正文需要新事务范围。数据操作及后置回调成功且影响行数为正时才提交。
- 正文写入并关闭后调用 `OnRollbacked` 登记根回滚清理。登记失败时清理尚未交给数据库的文件并停止写入。根确认回滚后使用 `CancellationToken.None` 清理一次，结果未知时保留文件。参见 [PostContentTest](test/PostContentTest.cs) 和 [FeedbackContentTest](test/FeedbackContentTest.cs)。
- [MessageService.SendAsync](src/Services/MessageService.cs) 先检查收件人，复用已有的只读集合，其余序列只枚举一次。没有收件人时直接返回零，否则在同一事务中插入消息和收件人记录。`Message` 与 `UserMessage` 使用模块的 MySQL 连接，不单独指定实体驱动。收件人写入失败或返回零行时检查回滚及正文清理，参见 [MessageContentTest](test/MessageContentTest.cs)。
- 用 [PostVotingTest](test/PostVotingTest.cs) 检查投票、统计更新及终结顺序。参与者按实际决议返回 `EnlistmentResult`，失败分支不提交。
