# Zongsoft.Discussions Community Forum

![License](https://img.shields.io/github/license/Zongsoft/Zongsoft.Discussions)
![NuGet Version](https://img.shields.io/nuget/v/Zongsoft.Discussions)
![NuGet Downloads](https://img.shields.io/nuget/dt/Zongsoft.Discussions)
![GitHub Stars](https://img.shields.io/github/stars/Zongsoft/Zongsoft.Discussions?style=social)

[English](README.md) | [简体中文](README.zh-Hans.md)

-----

[**Zongsoft.Discussions**](https://github.com/Zongsoft/Zongsoft.Discussions) is a community-forum backend that demonstrates how to build a pluggable application with the **Zongsoft** framework.

**_The documentation and implementation are still being improved. Follow the Zongsoft WeChat account and Knowledge Planet community for project updates._**

## Asynchronous data services

Domain data operations use Async methods, with cancellation tokens last. Consume query results with await foreach:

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

`GetTopmostsAsync` returns a materialized array. `GetThreadsAsync` prepares the exclusions for the first page before returning an asynchronous query sequence. Web routes and response data shapes remain consistent, and request cancellation reaches data operations. Post and thread content respects approval status, authorship, and moderator access.

## Transactions and external content

Discussions and Discussions.Web 1.1.0 require Core 8.8.0 and Web 8.3.0 respectively. The service stores text shorter than 500 characters inline. At 500 characters or more it writes the file before saving its path. The same rule applies to whitespace-only text.

Discussions uses [MySQL](database/Zongsoft.Discussions-mysql.sql). Configure one MySQL data source for the module with the matching `Zongsoft.Data.MySql` 8.2.0 driver. Publishing a topic or post commits the content record, links and statistics together. Post updates, feedback writes and message writes open an additional transaction scope only for external content.

External content requires a file provider that honors `FileMode.CreateNew` and rejects writes to existing paths. If writers can target the same path concurrently, the provider must create files atomically. An existence check before upload cannot guarantee this.

If writing the file fails inside a nested scope, the root transaction becomes rollback-only. Once the path reaches the database operation, the service attempts to delete the new file only after a confirmed root rollback. It keeps the file if the commit outcome is unknown.

`MessageService.SendAsync` accepts single-pass recipient sequences. With no recipients it returns zero without writing a message or a content file. Otherwise, it commits the message and its recipient records together. If the recipient write fails or affects zero rows, the message rolls back. If your deployment stores messages separately, migrate them and check message IDs, recipient links and content paths before switching.

## User identifiers

`UserIdentity` and `UserProfile` implement `IIdentifiable`. Their identifiers use `Users.Identifiers.User` (`Zongsoft.Security.User`) as the logical category and `UserId` as the key. Assigning an identifier requires this category and a key convertible to `uint`; invalid assignments throw `ArgumentException`.

## Local build and validation

The root solution `Zongsoft.Discussions.slnx` includes the domain library, Web API, and unit test projects. The Avalonia prototype has its own solution under `ui/avalonia`.

[GitHub Actions](.github/workflows/build.yaml) builds the domain library and Web API on pushes to `main`. It checks .NET 10 and 11 in Release using NuGet dependencies, with package generation disabled. Unit tests and the Avalonia prototype are validated separately.

Git checkout follows [.gitattributes](.gitattributes): text files use CRLF and shell scripts use LF on every platform, matching the formatting rules in `.editorconfig`.

Dependencies in `Directory.Packages.props` come from NuGet by default. Use the .NET 11 SDK for the backend and install the .NET 10 and .NET 11 runtimes for tests. Run the following commands from the repository root.

```powershell
dotnet build src/Zongsoft.Discussions.csproj -p:GeneratePackageOnBuild=false
dotnet build api/Zongsoft.Discussions.Web.csproj -p:GeneratePackageOnBuild=false
dotnet build ui/avalonia/desktop/Zongsoft.Discussions.Presentation.Desktop.csproj
dotnet build ui/avalonia/browser/Zongsoft.Discussions.Presentation.Browser.csproj
```

The browser project requires a WebAssembly workload matching the SDK. The backend and Web API use their configured target frameworks; Avalonia projects declare their own targets.

To validate source outputs from the adjacent framework checkout, build the corresponding Core and Web projects before enabling local references:

```powershell
dotnet build ../framework/Zongsoft.Core/src/Zongsoft.Core.csproj -f net10.0 -p:GeneratePackageOnBuild=false
dotnet build ../framework/Zongsoft.Web/src/Zongsoft.Web.csproj -f net10.0 -p:GeneratePackageOnBuild=false
dotnet build api/Zongsoft.Discussions.Web.csproj -f net10.0 -p:ZongsoftFrameworkPathReferenced=true -p:GeneratePackageOnBuild=false
```

Local references do not build framework automatically. Output directories, configurations, and target frameworks must match. To validate another target framework, change the target in all three commands together. Local reference mode disables packaging for the domain library and Web API.

Offline tests cover site isolation, content visibility, asynchronous file handling, pagination and transactional voting. The test project imports dependency versions from the adjacent `../framework/Directory.Packages.props`. The default package mode requires no local Core build. With the required package sources configured, run these commands from the repository root.

```powershell
dotnet test test/Zongsoft.Discussions.Tests.csproj -c Release -f net10.0 -p:GeneratePackageOnBuild=false
dotnet test test/Zongsoft.Discussions.Tests.csproj -c Release -f net11.0 -p:GeneratePackageOnBuild=false
```

The offline tests use in-memory dependencies. To test local assemblies, enable the local reference option shown above. Validate database integration, plugin loading, live HTTP requests and the Avalonia interface separately.

## NuGet publishing

The manual [Publish NuGet Packages](.github/workflows/publish-nuget.yaml) workflow publishes `Zongsoft.Discussions` and `Zongsoft.Discussions.Web` from `main`. It builds Release packages for .NET 10 and 11, then uses `NuGet/login@v1` with `id-token: write` to obtain a short-lived publishing key.

Configure the `release` GitHub environment with a `NUGET_USER` secret containing the nuget.org username. The [NuGet trusted publishing policy](https://www.nuget.org/account/trustedpublishing) must match owner `Zongsoft`, repository `discussions`, workflow filename `publish-nuget.yaml`, and environment `release`.

Before the first publish, create and inspect both packages locally:

```powershell
dotnet pack src/Zongsoft.Discussions.csproj -c Release -p:GeneratePackageOnBuild=false -o ./artifacts -bl:artifacts/domain.binlog
dotnet pack api/Zongsoft.Discussions.Web.csproj -c Release -p:GeneratePackageOnBuild=false -o ./artifacts -bl:artifacts/web.binlog
```

<a name="contribution"></a>
## Contributing

Please use **Issues** for bug reports and feature requests rather than general questions or consulting requests. Contributions are welcome through [pull requests](https://github.com/Zongsoft/Zongsoft.Discussions/pulls) and [issues](https://github.com/Zongsoft/Zongsoft.Discussions/issues).

For a new feature, open an issue with a detailed proposal before implementation. Early discussion helps coordinate work, avoid duplication, and shape the proposal into a change that can be accepted by the project.

Articles, blog posts, and videos about the project are also welcome. Contact us by [email](mailto:zongsoft@qq.com) if you would like your material to be shared on the [Zongsoft blog](http://zongsoft.com/blog).

> Before asking for help, consider reading [How To Ask Questions The Smart Way](http://www.catb.org/~esr/faqs/smart-questions.html) and [How to Report Bugs Effectively](https://www.chiark.greenend.org.uk/~sgtatham/bugs.html). Clear, reproducible questions are much easier to answer.

<a name="sponsor"></a>
## Sponsorship

You can support the project in the following ways:

1. Follow the **Zongsoft WeChat** account and support its articles.
2. Join the **Zongsoft Knowledge Planet** community for online Q&A and technical support.
3. [Email us](mailto:zongsoft@qq.com) if your organization needs on-site assistance, training, a specific feature, or an expedited fix.

[![Zongsoft WeChat account](https://raw.githubusercontent.com/Zongsoft/guidelines/main/zongsoft-qrcode%28wechat%29.png)](http://weixin.qq.com/r/zy-g_GnEWTQmrS2b93rd)

<a name="license"></a>
## License

This project is licensed under the [MIT License](LICENSE).
