/*
 *   _____                                ______
 *  /_   /  ____  ____  ____  _________  / __/ /_
 *    / /  / __ \/ __ \/ __ \/ ___/ __ \/ /_/ __/
 *   / /__/ /_/ / / / / /_/ /\_ \/ /_/ / __/ /_
 *  /____/\____/_/ /_/\__  /____/\____/_/  \__/
 *                   /____/
 *
 * Authors:
 *   钟峰(Popeye Zhong) <zongsoft@qq.com>
 *
 * Copyright (c) Zongsoft Studio. All rights reserved.
 *
 * Licensed under the MIT License (see LICENSE).
 */

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

using Zongsoft.IO;
using Zongsoft.Data;
using Zongsoft.Data.Transactions;
using Zongsoft.Services;
using Zongsoft.Security;
using Zongsoft.Configuration;

using Zongsoft.Discussions.Models;

namespace Zongsoft.Discussions;

internal static class Utility
{
	#region 常量定义
	private const string CONTENT_TYPE_EMBEDDED_SUFFIX = "+embedded";
	#endregion

	#region 内容处理
	public static bool IsContentEmbedded(string contentType)
	{
		if(string.IsNullOrEmpty(contentType))
			return true;

		return contentType.TrimEnd().EndsWith(CONTENT_TYPE_EMBEDDED_SUFFIX, StringComparison.OrdinalIgnoreCase);
	}

	public static string GetContentType(string contentType, bool embedded)
	{
		if(string.IsNullOrWhiteSpace(contentType))
			contentType = "text/plain";
		else
			contentType = contentType.Trim();

		if(embedded)
		{
			if(contentType.EndsWith(CONTENT_TYPE_EMBEDDED_SUFFIX, StringComparison.OrdinalIgnoreCase))
				return contentType;
			else
				return contentType + CONTENT_TYPE_EMBEDDED_SUFFIX;
		}
		else
		{
			if(contentType.EndsWith(CONTENT_TYPE_EMBEDDED_SUFFIX, StringComparison.OrdinalIgnoreCase))
				return contentType.Substring(0, contentType.Length - CONTENT_TYPE_EMBEDDED_SUFFIX.Length);
			else
				return contentType;
		}
	}

	public static ValueTask SetContentAsync<T>(IDataDictionary<T> data, Func<IDataDictionary<T>, string> getFilePath, CancellationToken cancellation)
	{
		var content = PrepareContent(data, cancellation);
		return content == null ? default : WriteContentAsync(data, content, getFilePath(data), cancellation);
	}

	public static async ValueTask<int> SaveContentAsync<T>(IDataDictionary<T> data, Func<IDataDictionary<T>, string> getFilePath, Func<ValueTask<int>> save, CancellationToken cancellation)
	{
		var content = PrepareContent(data, cancellation);

		if(content == null)
			return await save();

		await using var transaction = new Transaction();
		await WriteContentAsync(data, content, getFilePath(data), cancellation);
		var count = await save();

		if(count > 0)
			await transaction.CommitAsync(cancellation);

		return count;
	}

	private static string PrepareContent(IDataDictionary data, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();

		if(!data.TryGetValue<string>("Content", out var content))
			return null;

		if(content != null && content.Length >= 500)
			return content;

		data.TrySetValue("ContentType", GetContentType(data.GetValue<string>("ContentType", null), true));
		return null;
	}

	private static async ValueTask WriteContentAsync(IDataDictionary data, string content, string path, CancellationToken cancellation)
	{
		var root = TransactionContext.Current.Root;

		try
		{
			await WriteTextFileAsync(path, content, cancellation);
			cancellation.ThrowIfCancellationRequested();
			data.SetValue("Content", path);
			data.SetValue("ContentType", GetContentType(data.GetValue<string>("ContentType", null), false));
		}
		catch
		{
			await DeleteFileAsync(path, CancellationToken.None);
			throw;
		}

		await ObserveContentAsync(root, path);
	}

	private static async ValueTask ObserveContentAsync(TransactionContext root, string path)
	{
		root.Completed += OnCompletedAsync;

		// 写文件期间根事务可能已开始终结，此时路径尚未交给数据库。
		if(root.IsCompletionRequested)
		{
			root.Completed -= OnCompletedAsync;
			await DeleteAsync();
			throw new InvalidOperationException();
		}

		ValueTask OnCompletedAsync(object sender, EventArgs args, CancellationToken cancellation)
		{
			root.Completed -= OnCompletedAsync;
			return root.Status == TransactionStatus.Aborted ? DeleteAsync() : default;
		}

		async ValueTask DeleteAsync()
		{
			if(Interlocked.Exchange(ref path, null) is string file)
				await DeleteFileAsync(file, CancellationToken.None);
		}
	}

	public static string[] GetTags(string text)
	{
		if(string.IsNullOrEmpty(text))
			return Array.Empty<string>();

		int position = -1;
		var list = new List<string>();

		for(int i = 0; i < text.Length; i++)
		{
			if(text[i] == ',' || text[i] == ';')
			{
				if(i - position > 1)
					list.Add(text.Substring(position + 1, i - position - 1));

				position = i;
			}
		}

		if(position < text.Length - 1)
			list.Add(text.Substring(position + 1));

		if(list.Count > 0)
			return list.ToArray();
		else
			return Array.Empty<string>();
	}
	#endregion

	#region 文件操作
	public static async ValueTask<bool> DeleteFileAsync(string path, CancellationToken cancellation)
	{
		if(string.IsNullOrWhiteSpace(path))
			return false;

		try
		{
			return await FileSystem.File.DeleteAsync(path, cancellation);
		}
		catch
		{
			return false;
		}
	}

	public static async ValueTask<string> ReadTextFileAsync(string path, CancellationToken cancellation)
	{
		if(string.IsNullOrWhiteSpace(path))
			throw new ArgumentNullException(nameof(path));

		try
		{
			if(!await FileSystem.File.ExistsAsync(path, cancellation))
				return string.Empty;

			await using var stream = await FileSystem.File.OpenAsync(path, FileMode.Open, FileAccess.Read, cancellation);
			using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true, 1024, true);
			return await reader.ReadToEndAsync(cancellation);
		}
		catch(OperationCanceledException) when(cancellation.IsCancellationRequested)
		{
			throw;
		}
		catch
		{
			return string.Empty;
		}
	}

	private static async ValueTask WriteTextFileAsync(string path, string content, CancellationToken cancellation)
	{
		if(string.IsNullOrWhiteSpace(path))
			throw new ArgumentNullException(nameof(path));

		await using var stream = await FileSystem.File.OpenAsync(path, FileMode.Create, FileAccess.Write, cancellation);
		await using var writer = new StreamWriter(stream, System.Text.Encoding.UTF8, 1024, true);
		await writer.WriteAsync(content.AsMemory(), cancellation);
	}

	public static string GetFilePath(string relativePath = null) => GetFilePath(0, 0, relativePath);
	public static string GetFilePath(uint siteId, string relativePath = null) => GetFilePath(siteId, 0, relativePath);

	/// <summary>获取特定规则的文件存储路径。</summary>
	/// <param name="siteId">指定的站点编号，零表示当前用户所在的站点。</param>
	/// <param name="userId">指定的用户编号，零表示当前用户。</param>
	/// <param name="relativePath">相对路径，如果以斜杠符“/”打头表示忽略编号为零的层级。</param>
	/// <returns>返回的文件存储路径。</returns>
	/// <remarks>
	///		<list type="list">
	///			<item>根目录下的指定子目录：<code>GetFilePath(0, 0, "/apps");</code></item>
	///
	///			<item>指定站点下的子目录：<code>GetFilePath(1, 0, "/sub");</code></item>
	///			<item>指定站点下的当前用户子目录：<code>GetFilePath(1, 0, "sub");</code></item>
	///			<item>指定站点下的指定用户子目录：<code>GetFilePath(1, 100, "sub");</code></item>
	///
	///			<item>指定用户下的子目录：<code>GetFilePath(0, 100, "/sub");</code></item>
	///			<item>当前站点下的当前用户子目录：<code>GetFilePath(0, 0, "sub");</code></item>
	///			<item>当前站点下的指定用户子目录：<code>GetFilePath(0, 100, "sub");</code></item>
	///		</list>
	/// </remarks>
	public static string GetFilePath(uint siteId, uint userId, string relativePath = null)
	{
		var basePath = ApplicationContext.Current.Configuration.GetOptionValue<string>("/Discussions/General:BasePath");

		if(string.IsNullOrWhiteSpace(basePath))
			return string.Empty;

		if(relativePath != null && relativePath.StartsWith("/"))
		{
			relativePath = relativePath.TrimStart('/');

			if(siteId == 0)
			{
				if(userId == 0)
					return Zongsoft.IO.Path.Combine(basePath, relativePath);
				else
					return Zongsoft.IO.Path.Combine(basePath, "user-" + userId.ToString(), relativePath);
			}
			else
			{
				if(userId == 0)
					return Zongsoft.IO.Path.Combine(basePath, "site-" + siteId.ToString(), relativePath);
				else
					return Zongsoft.IO.Path.Combine(basePath, "site-" + siteId.ToString(), "user-" + userId.ToString(), relativePath);
			}
		}

		if(siteId == 0 || userId == 0)
		{
			var principal = ApplicationContext.Current.Principal as Zongsoft.Security.CredentialPrincipal;

			if(principal != null && principal.Identity.IsAuthenticated)
			{
				if(userId == 0)
					userId = principal.Identity.GetIdentifier<uint>();

				if(siteId == 0)
				{
					if(principal.Identity.TryGetClaim<uint>(nameof(UserProfile.SiteId), out var value))
						siteId = value;
				}
			}
		}

		if(siteId == 0)
		{
			if(userId == 0)
				return Zongsoft.IO.Path.Combine(basePath, "anonymous", relativePath);
			else
				return Zongsoft.IO.Path.Combine(basePath, "user-" + userId.ToString(), relativePath);
		}
		else
		{
			if(userId == 0)
				return Zongsoft.IO.Path.Combine(basePath, "site-" + siteId.ToString(), relativePath);
			else
				return Zongsoft.IO.Path.Combine(basePath, "site-" + siteId.ToString(), "user-" + userId.ToString(), relativePath);
		}
	}
	#endregion
}
