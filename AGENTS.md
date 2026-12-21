## 硬性要求

- C# 不使用 using 类型或命名空间别名；名称冲突处使用相对命名空间或完整限定类型名。
- 文本文件使用 CRLF 换行符，代码文件使用 Tab 缩进；`.cmd` 文件必须使用 CRLF，`.sh` 文件遵循 `.gitattributes` 使用 LF。
- 代码中不允许连续两个及以上空行；不做与任务无关的重排。
- 开始工作前阅读目标目录就近的 `AGENTS.md`、`SKILL.md`、项目文件、插件产物和相关文档。
- 保留工作树中的用户修改；不要重置、覆盖或顺手整理任务范围外的差异。

## 仓库概览

本仓库是基于 Zongsoft Framework 的社区论坛示例与业务模块，不是 Framework 公共契约的归属地。
- `src`：领域模型、数据服务、数据过滤、安全身份和插件模块；主库支持 .NET 10、11。
- `api`：基于 `Zongsoft.Web` 的 Web 控制器与 Web 插件产物。
- `database`：Discussions 使用 [MySQL 建库脚本](database/Zongsoft.Discussions-mysql.sql)。消息和收件人关系与论坛数据共用同一 MySQL 数据源。
- `docs/http`：API 调试请求；`docs/templates`：归档等功能使用的打包模板。
- `ui/avalonia`：独立的 Avalonia 桌面与浏览器原型，不属于主解决方案。

NuGet 版本由 `Directory.Packages.props` 集中管理。`Directory.Build.props` 默认引用 NuGet 包；只有明确设置 `ZongsoftFrameworkPathReferenced=true` 且相邻 `../framework` 存在时，项目才改用本地 Framework 程序集。

## 高风险契约

- `src/Zongsoft.Discussions.mapping`、`src/Models`、`database/*.sql` 和服务查询字段共同描述数据契约；更改实体、键、序列、默认值或关系时必须联动检查。
- `SiteId` 是租户边界，`DataValidator` 会依据当前 `UserIdentity` 注入或限制站点条件。不要让查询、写入、导入或新增端点绕过站点隔离。
- 帖子和主题的审核可见性、内容内嵌/外置读取、作者权限以及论坛统计字段彼此关联；修改一个环节时搜索服务、过滤器、控制器和映射中的全部调用方。
- `*.plugin`、`*.option`、`*.mapping`、`*.deploy` 作为 NuGet 产物交付。修改模块名、类型名、插件挂载点、选项键或打包路径时同步检查项目文件和调用方。
- `Properties/Resources.Designer.cs` 是生成文件；优先修改 `.resx`，仅通过相应生成流程更新设计器文件。

## 操作边界

- 不提交真实令牌、Cookie、连接字符串、对象存储凭据、NuGet API Key 或论坛用户数据；提交前检查 `.http`、配置示例和日志。
- 数据库脚本可能创建、删除或重建对象；未经明确要求，不对真实数据库执行。
- `build.cake` 的 `clean` 会清理输出，`pack` 会使用 `NUGET_API_KEY` 推送包；未经明确要求，不运行发布或推包任务。
- API 调试请求、对象存储访问和身份质询可能连接外部系统；默认只做离线或本地临时环境验证。

## 验证

- ASP.NET API 项目不编写单元测试；通过定向构建和具备环境后的 HTTP 集成验证检查。业务库单元测试不引用 API 程序集。
- 文档改动检查相对链接、CRLF、`git diff --check` 和实际差异，不必运行构建。
- 领域库改动优先构建 `src/Zongsoft.Discussions.csproj`；API 改动构建 `api/Zongsoft.Discussions.Web.csproj`。
- 公共模型、映射或多目标依赖变化分别验证 `net10.0`、`net11.0`。
- 离线回归项目为 `test/Zongsoft.Discussions.Tests.csproj`，覆盖站点验证、内容过滤、文件写入、分页及事务顺序。测试依赖版本导入相邻 framework 的中央配置。仅在本地程序集模式下需要预先构建对应目标框架的 Core。测试使用内存数据与文件提供程序，不启动插件宿主或连接外部服务。数据库、文件存储和完整授权流程的集成验证应使用临时资源与隔离身份。
- Avalonia 原型按其就近说明单独验证，不因后端改动默认构建 UI。

## 事务与外置正文

- 按[维护技能](SKILL.md#异步服务与内容)核对正文存储。文件写入和关闭成功后才能保存路径，纯空白正文也按长度判断。覆盖 499 和 500 个字符的边界。
- 发布主题和帖子时，在服务中按业务顺序准备正文、插入记录、完成关联及统计，最后显式提交。内嵌正文也要保证这些写入处于同一事务。帖子更新与反馈单次写入仅为外置正文新建事务范围。
- 验证零行、异常、取消、写文件期间外层回滚和部分提交，同时核对数据库记录与文件。发送消息时，验证只能枚举一次的收件人序列不会丢失首项。消息和收件人关系须在同一根事务中完成。收件人写入失败或返回零行时不得提交消息。
- 发布验证使用 NuGet 模式，分别核对领域库和 Web 插件的实际依赖、部署产物及目标框架。本地引用模式禁用打包。
