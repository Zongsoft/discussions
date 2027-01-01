# Zongsoft.Discussions 社区论坛系统

![License](https://img.shields.io/github/license/Zongsoft/Zongsoft.Discussions)
![NuGet Version](https://img.shields.io/nuget/v/Zongsoft.Discussions)
![NuGet Downloads](https://img.shields.io/nuget/dt/Zongsoft.Discussions)
![Github Stars](https://img.shields.io/github/stars/Zongsoft/Zongsoft.Discussions?style=social)

[English](README.md) | [简体中文](README.zh-Hans.md)

-----

[**Zongsoft.Discussions**](https://github.com/Zongsoft/Zongsoft.Discussions) 是一个社区论坛的后端系统，这个项目旨在展示 **Zongsoft** 插件式应用开发。


**_文档正在撰写中，代码也还在持续完善中。请关注我们的微信公号和知识星球以获得最新进展及通知！_**


## 异步数据服务

领域服务的数据操作使用 Async 方法，取消令牌位于末尾。查询结果通过 await foreach 读取，例如：

```csharp
await foreach(var thread in forumService.GetPinnedThreadsAsync(forumId, "*", cancellation))
{
	Console.WriteLine(thread.Title);
}

var threads = await forumService.GetThreadsAsync(forumId, "*", cancellation);
await foreach(var thread in threads.WithCancellation(cancellation))
{
	Console.WriteLine(thread.Title);
}
```

`GetTopmostsAsync` 返回已经读取完成的主题数组；`GetThreadsAsync` 先准备首页的排除条件，再返回可枚举的查询结果。Web 路由与响应的数据形状保持一致，请求取消会传递给数据操作。帖子与主题内容遵循审核状态、作者和版主权限。

## 事务与外置正文

Discussions 和 Discussions.Web 1.1.0 分别需要 Core 8.8.0 和 Web 8.3.0。正文长度小于 500 时直接存入数据库，达到 500 时先写文件，再保存路径。纯空白正文遵循相同规则。

Discussions 使用 [MySQL](database/Zongsoft.Discussions-mysql.sql)。请为模块配置同一 MySQL 数据源，并使用配套的 `Zongsoft.Data.MySql` 8.4.0 驱动。发布主题或帖子时，正文记录、关联信息和统计一起提交。更新帖子、写入反馈或写入消息时，只为外置正文额外开启事务范围。

外置正文要求文件存储支持 `FileMode.CreateNew`，遇到同名文件时须拒绝写入并保留已有文件。并发写入同一路径时，存储提供程序须保证独占新建。仅在上传前检查文件是否存在无法保证这一点。

在外层事务中写入外置正文时，写文件失败会使根事务只能回滚。路径交给数据库后，服务在根事务确认回滚时尝试删除新文件。提交结果未知时，文件会保留。

`MessageService.SendAsync` 支持只能读取一次的收件人序列。没有收件人时返回零，不写入消息或正文文件。发送时，消息与收件人记录一起提交。收件人写入失败或返回零行时，消息也会回滚。已有独立消息存储的部署需在切换前迁移消息并核对消息编号、收件人关系及正文路径。

## 用户标识

`UserIdentity` 和 `UserProfile` 实现 `IIdentifiable`。标识使用 `Users.Identifiers.User`（`Zongsoft.Security.User`）作为逻辑类别，以 `UserId` 为键。赋值时必须匹配该类别，且键能转换为 `uint`；无效赋值抛出 `ArgumentException`。

## 本地构建与验证

根目录的 `Zongsoft.Discussions.slnx` 包含领域库、Web API 和单元测试项目。Avalonia 原型的独立解决方案位于 `ui/avalonia`。

[GitHub Actions](.github/workflows/build.yaml) 在提交推送到 `main` 时构建领域库和 Web API，使用 NuGet 依赖验证 .NET 10、11 的 Release 编译，并关闭构建时制包。单元测试和 Avalonia 原型单独验证。

Git 按 [.gitattributes](.gitattributes) 在各平台检出普通文本为 CRLF、Shell 脚本为 LF，与 `.editorconfig` 的格式规则保持一致。

依赖版本由 `Directory.Packages.props` 指定，默认从 NuGet 还原。使用 .NET 11 SDK 构建后端，运行测试需要相应的 .NET 10 和 .NET 11 运行时。在仓库根目录执行以下命令。

```powershell
dotnet build src/Zongsoft.Discussions.csproj -p:GeneratePackageOnBuild=false
dotnet build api/Zongsoft.Discussions.Web.csproj -p:GeneratePackageOnBuild=false
dotnet build ui/avalonia/desktop/Zongsoft.Discussions.Presentation.Desktop.csproj
dotnet build ui/avalonia/browser/Zongsoft.Discussions.Presentation.Browser.csproj
```

浏览器项目需要安装与 SDK 匹配的 WebAssembly 工作负载。后端和 Web API 的目标框架由项目配置决定，Avalonia 项目使用其自身声明的目标框架。

需要验证相邻 framework 的源码输出时，先构建对应的 Core、Web 项目，再使用本地引用：

```powershell
dotnet build ../framework/Zongsoft.Core/src/Zongsoft.Core.csproj -f net10.0 -p:GeneratePackageOnBuild=false
dotnet build ../framework/Zongsoft.Web/src/Zongsoft.Web.csproj -f net10.0 -p:GeneratePackageOnBuild=false
dotnet build api/Zongsoft.Discussions.Web.csproj -f net10.0 -p:ZongsoftFrameworkPathReferenced=true -p:GeneratePackageOnBuild=false
```

本地引用不会自动构建 framework；目录、配置和目标框架必须与其输出一致。验证其他目标框架时，同步调整上述三条命令中的目标框架。本地引用模式禁用领域库和 Web API 打包。

离线回归覆盖站点隔离、内容可见性、异步文件读写、分页与投票事务。测试项目从相邻的 `../framework/Directory.Packages.props` 导入测试依赖版本。默认包模式无需预编译 Core。已配置所需包源时，在仓库根目录执行以下命令。

```powershell
dotnet test test/Zongsoft.Discussions.Tests.csproj -c Release -f net10.0 -p:GeneratePackageOnBuild=false
dotnet test test/Zongsoft.Discussions.Tests.csproj -c Release -f net11.0 -p:GeneratePackageOnBuild=false
```

使用内存依赖的离线测试不连接数据库。验证本地程序集时请启用上面的本地引用选项。数据库集成、插件加载、真实 HTTP 请求与 Avalonia 界面需要单独验证。

## NuGet 发布

手动工作流 [Publish NuGet Packages](.github/workflows/publish-nuget.yaml) 从 `main` 发布 `Zongsoft.Discussions` 和 `Zongsoft.Discussions.Web`，先生成 .NET 10、11 的 Release 包，再通过 `NuGet/login@v1` 和 `id-token: write` 获取短期发布密钥。

在 GitHub 的 `release` 环境中配置 `NUGET_USER` secret，值为 nuget.org 用户名。[NuGet Trusted Publishing 策略](https://www.nuget.org/account/trustedpublishing)须匹配所有者 `Zongsoft`、仓库 `discussions`、工作流文件名 `publish-nuget.yaml` 和环境 `release`。

首次发布前，先在本地生成并检查两个包的内容：

```powershell
dotnet pack src/Zongsoft.Discussions.csproj -c Release -p:GeneratePackageOnBuild=false -o ./artifacts -bl:artifacts/domain.binlog
dotnet pack api/Zongsoft.Discussions.Web.csproj -c Release -p:GeneratePackageOnBuild=false -o ./artifacts -bl:artifacts/web.binlog
```

<a name="contribution"></a>
## 贡献

请不要在项目的 **I**ssues 中提交询问(**Q**uestion)以及咨询讨论，**I**ssue 是用来报告问题(**B**ug)和功能特性(**F**eature)。如果你希望参与贡献，欢迎提交 代码合并请求(_[**P**ull**R**equest](https://github.com/Zongsoft/Zongsoft.Discussions/pulls)_) 或问题反馈(_[**I**ssue](https://github.com/Zongsoft/Zongsoft.Discussions/issues)_)。

对于新功能，请务必创建一个功能反馈(_[**I**ssue](https://github.com/Zongsoft/Zongsoft.Discussions/issues)_)来详细描述你的建议，以便我们进行充分讨论，这也将使我们更好的协调工作防止重复开发，并帮助你调整建议或需求，使之成功地被接受到项目中。

欢迎你为我们的开源项目撰写文章进行推广，如果需要我们在官网(_[http://zongsoft.com/blog](http://zongsoft.com/blog)_) 中转发你的文章、博客、视频等可通过 [**电子邮件**](mailto:zongsoft@qq.com) 联系我们。

> 强烈推荐阅读 [《提问的智慧》](https://github.com/ryanhanwu/How-To-Ask-Questions-The-Smart-Way/blob/main/README-zh_CN.md)、[《如何向开源社区提问题》](https://github.com/seajs/seajs/issues/545) 和 [《如何有效地报告 Bug》](http://www.chiark.greenend.org.uk/~sgtatham/bugs-cn.html)、[《如何向开源项目提交无法解答的问题》](https://zhuanlan.zhihu.com/p/25795393)，更好的问题更容易获得帮助。


<a name="sponsor"></a>
## 支持赞助

非常期待您的支持与赞助，可以通过下面几种方式为我们提供必要的资金支持：

1. 关注 **Zongsoft 微信公众号**，对我们的文章进行打赏；
2. 加入 [**Zongsoft 知识星球号**](https://t.zsxq.com/2nyjqrr)，可以获得在线问答和技术支持；
3. 如果您的企业需要现场技术支持与辅导，又或者需要特定新功能、即刻的错误修复等请[发邮件](mailto:zongsoft@qq.com)给我。

[![微信公号](https://raw.githubusercontent.com/Zongsoft/guidelines/main/zongsoft-qrcode%28wechat%29.png)](http://weixin.qq.com/r/zy-g_GnEWTQmrS2b93rd)


<a name="license"></a>
## 授权协议

本项目采用 [MIT](LICENSE) 授权协议。
