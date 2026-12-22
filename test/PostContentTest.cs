using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Zongsoft.Data;
using Zongsoft.Data.Transactions;
using Zongsoft.Discussions.Models;
using Zongsoft.Discussions.Services;

namespace Zongsoft.Discussions.Tests;

public class PostContentTest
{
	[Theory]
	[InlineData(TransactionStatus.Committed, true)]
	[InlineData(TransactionStatus.Aborted, false)]
	[InlineData(TransactionStatus.Undetermined, true)]
	[InlineData(null, false)]
	public async Task Insert_DeletesContentOnlyAfterRollback(TransactionStatus? status, bool keep)
	{
		await using var scope = new TestScope();
		using var cancellation = new CancellationTokenSource();
		scope.Calls.Handler = (method, _) =>
		{
			switch(method.Name)
			{
				case "SelectAsync":
					return new RecordStream<Forum>([Model.Build<Forum>()]);
				case "InsertAsync":
					Assert.True(scope.Files.Exists);
					if(status.HasValue)
						Assert.True(Transaction.Current.Context.Enlist(new Participant(status.Value)));
					else
						cancellation.Cancel();
					return TestRecords.Reply(1);
				default:
					throw new InvalidOperationException(method.Name);
			}
		};

		var service = new PostProbe(scope);
		if(status == null)
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.InsertCoreAsync(cancellation.Token).AsTask());
		else if(status == TransactionStatus.Committed)
			Assert.Equal(1, await service.InsertCoreAsync(cancellation.Token));
		else
		{
			var error = await Assert.ThrowsAsync<TransactionException>(() => service.InsertCoreAsync(cancellation.Token).AsTask());
			Assert.Equal(status, error.Status);
		}

		Assert.Equal(keep, scope.Files.Exists);
		Assert.Null(Transaction.Current);
	}

	[Theory]
	[InlineData(false, true)]
	[InlineData(false, false)]
	[InlineData(true, true)]
	[InlineData(true, false)]
	public async Task Write_OuterTransactionDeterminesWhetherToKeepTheFile(bool update, bool commit)
	{
		await using var scope = new TestScope();
		scope.Calls.Handler = (method, _) => method.Name switch
		{
			"SelectAsync" => new RecordStream<Forum>([Model.Build<Forum>()]),
			"InsertAsync" or "UpdateAsync" => TestRecords.Reply(1),
			_ => throw new InvalidOperationException(method.Name),
		};

		await using var transaction = new Transaction();
		var service = new PostProbe(scope);
		var cancellation = TestContext.Current.CancellationToken;
		Assert.Equal(1, update ? await service.UpdateCoreAsync(cancellation) : await service.InsertCoreAsync(cancellation));
		Assert.True(scope.Files.Exists);

		if(commit)
			await transaction.CommitAsync(TestContext.Current.CancellationToken);
		else
			await transaction.RollbackAsync(TestContext.Current.CancellationToken);

		Assert.Equal(commit, scope.Files.Exists);
		Assert.Equal<string>(commit ? ["OpenAsync"] : ["OpenAsync", "DeleteAsync"], scope.Files.Calls);
	}

	[Theory]
	[InlineData(0, TransactionStatus.Aborted)]
	[InlineData(1, TransactionStatus.Committed)]
	public async Task Insert_InlinePostStillUsesPublishingTransaction(int rows, TransactionStatus expected)
	{
		await using var scope = new TestScope();
		TransactionContext transaction = null;
		scope.Calls.Handler = (method, _) =>
		{
			if(method.Name == "SelectAsync")
				return new RecordStream<Forum>([Model.Build<Forum>()]);

			Assert.Equal("InsertAsync", method.Name);
			transaction = TransactionContext.Current;
			return TestRecords.Reply(rows);
		};

		Assert.Equal(rows, await new PostProbe(scope).InsertCoreAsync(TestContext.Current.CancellationToken, 499));
		Assert.NotNull(transaction);
		Assert.Equal(expected, transaction.Status);
		Assert.Empty(scope.Files.Calls);
	}

	[Fact]
	public async Task Update_FailedCreationLeavesExistingContentUntouched()
	{
		await using var scope = new TestScope();
		var original = scope.Files.Content;
		var failure = new IOException();
		scope.Files.OpenFailure = failure;
		var service = new PostProbe(scope);

		await using(var root = new Transaction())
		{
			var error = await Assert.ThrowsAsync<IOException>(() => service.UpdateCoreAsync(TestContext.Current.CancellationToken).AsTask());
			Assert.Same(failure, error);
			Assert.True(root.Context.IsRollbackOnly);
			await root.RollbackAsync();
		}

		Assert.Equal(["OpenAsync"], scope.Files.Calls);
		Assert.Equal(FileMode.CreateNew, scope.Files.OpenMode);
		Assert.True(scope.Files.Exists);
		Assert.Equal(original, scope.Files.Content);
	}

	[Fact]
	public async Task Update_CallbackFailureRollsBackBeforeCleanup()
	{
		await using var scope = new TestScope();
		var failure = new InvalidOperationException();
		TransactionContext context = null;
		scope.Calls.Handler = (method, _) =>
		{
			Assert.Equal("UpdateAsync", method.Name);
			context = TransactionContext.Current;
			return TestRecords.Failure<int>(failure);
		};

		var service = new PostProbe(scope);
		var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateCoreAsync(TestContext.Current.CancellationToken).AsTask());

		Assert.Same(failure, error);
		Assert.NotNull(context);
		Assert.Equal(TransactionStatus.Aborted, context.Status);
		Assert.Equal(["OpenAsync", "DeleteAsync"], scope.Files.Calls);
	}

	[Theory]
	[InlineData(TransactionStatus.Aborted)]
	[InlineData(TransactionStatus.Undetermined)]
	public async Task Update_FailedChildWaitsForRootRollbackResult(TransactionStatus status)
	{
		await using var scope = new TestScope();
		await using var root = new Transaction();
		Assert.True(root.Context.Enlist(new Participant(status)));
		var failure = new InvalidOperationException();
		scope.Calls.Handler = (_, _) => TestRecords.Failure<int>(failure);

		var service = new PostProbe(scope);
		Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateCoreAsync(TestContext.Current.CancellationToken).AsTask()));
		Assert.Equal(["OpenAsync"], scope.Files.Calls);

		if(status == TransactionStatus.Aborted)
			await root.RollbackAsync(TestContext.Current.CancellationToken);
		else
			await Assert.ThrowsAsync<TransactionException>(() => root.RollbackAsync(TestContext.Current.CancellationToken));

		Assert.Equal(status, root.Context.Status);
		Assert.Equal(status != TransactionStatus.Aborted, scope.Files.Exists);
	}

	[Fact]
	public async Task Update_RootCannotRollbackDuringDatabaseWrite()
	{
		await using var scope = new TestScope();
		await using var root = new Transaction();
		scope.Calls.Handler = (_, _) => new ValueTask<int>(RollbackAsync());

		var service = new PostProbe(scope);
		await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateCoreAsync(TestContext.Current.CancellationToken).AsTask());
		Assert.Equal(TransactionStatus.Active, root.Context.Status);
		Assert.True(root.Context.IsRollbackOnly);
		await root.RollbackAsync(TestContext.Current.CancellationToken);
		Assert.Equal(["OpenAsync", "DeleteAsync"], scope.Files.Calls);

		async Task<int> RollbackAsync()
		{
			await root.RollbackAsync(TestContext.Current.CancellationToken);
			return 1;
		}
	}

	[Fact]
	public async Task Update_RollbackDuringFileWriteSkipsDatabase()
	{
		await using var scope = new TestScope();
		await using var root = new Transaction();
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		scope.Files.WriteRelease = release.Task;
		var writes = 0;
		scope.Calls.Handler = (_, _) => { writes++; return TestRecords.Reply(1); };
		var cancellation = TestContext.Current.CancellationToken;
		var operation = new PostProbe(scope).UpdateCoreAsync(cancellation).AsTask();

		try
		{
			await scope.Files.Writing.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
			await root.DisposeAsync();
		}
		finally { release.TrySetResult(); }

		await Assert.ThrowsAsync<InvalidOperationException>(() => operation);
		Assert.Equal(0, writes);
		Assert.Equal(["OpenAsync", "DeleteAsync"], scope.Files.Calls);
	}

	[Theory]
	[InlineData(499, 0)]
	[InlineData(500, 0)]
	[InlineData(500, 2)]
	[InlineData(500, 4)]
	public async Task Thread_PublishesContentLinksAndStatisticsInOneTransaction(int length, int failAt)
	{
		await using var scope = new TestScope(context => new PostProbe(context));
		scope.Login(42);
		var content = new string('t', length);
		var post = Model.Build<Post>(item =>
		{
			item.PostId = 123;
			item.Content = content;
		});
		var thread = Model.Build<Models.Thread>(item =>
		{
			item.ThreadId = 21;
			item.ForumId = 23;
			item.SiteId = 17;
			item.CreatorId = 42;
			item.Title = "topic";
			item.CreatedTime = DateTime.UtcNow;
			item.Post = post;
		});
		var updates = 0;
		var failure = new InvalidOperationException();
		TransactionContext transaction = null;
		scope.Calls.Handler = (method, _) =>
		{
			switch(method.Name)
			{
				case "SelectAsync" when transaction == null:
					return new RecordStream<Forum>([Model.Build<Forum>()]);
				case "InsertAsync":
					transaction = TransactionContext.Current;
					Assert.NotNull(transaction);
					Assert.Equal(length == 500 ? scope.Files.Path : content, post.Content);
					return TestRecords.Reply(1);
				case "SelectAsync":
					Assert.Equal(2, updates);
					Assert.Same(transaction, TransactionContext.Current);
					return new RecordStream<UserProfile>([Model.Build<UserProfile>()]);
				case "UpdateAsync":
					Assert.Same(transaction, TransactionContext.Current);
					Assert.Equal(TransactionStatus.Active, transaction.Status);
					return ++updates == failAt ? TestRecords.Failure<int>(failure) : TestRecords.Reply(1);
				default:
					throw new InvalidOperationException(method.Name);
			}
		};

		var service = new ThreadProbe(scope);
		var cancellation = TestContext.Current.CancellationToken;

		if(failAt == 0)
		{
			Assert.Equal(1, await service.InsertCoreAsync(thread, cancellation));
			Assert.Equal(4, updates);
			Assert.Equal(post.PostId, thread.PostId);
			Assert.Equal(thread.ThreadId, post.ThreadId);
			Assert.Equal(TransactionStatus.Committed, transaction.Status);
			Assert.Equal<string>(length == 500 ? ["OpenAsync"] : [], scope.Files.Calls);
		}
		else
		{
			Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => service.InsertCoreAsync(thread, cancellation).AsTask()));
			Assert.Equal(failAt, updates);
			Assert.Equal(TransactionStatus.Aborted, transaction.Status);
			Assert.Equal(["OpenAsync", "DeleteAsync"], scope.Files.Calls);
		}

		Assert.Null(Transaction.Current);
	}

	private sealed class ThreadProbe : ThreadService
	{
		public ThreadProbe(TestScope scope) : base(scope.Services) => this.DataAccess = scope.Accessor;

		public ValueTask<int> InsertCoreAsync(Models.Thread thread, CancellationToken cancellation)
		{
			var schema = DispatchProxy.Create<ISchema, InvocationProxy>();
			((InvocationProxy)(object)schema).Handler = (_, _) => schema;
			return base.OnInsertAsync(DataDictionary.GetDictionary<Models.Thread>(thread), schema, new DataInsertOptions(), cancellation);
		}
	}

	private sealed class Participant(TransactionStatus status) : IEnlistment
	{
		public ValueTask<EnlistmentResult> CommitAsync() => ValueTask.FromResult(new EnlistmentResult(status));
		public ValueTask<EnlistmentResult> RollbackAsync() => ValueTask.FromResult(new EnlistmentResult(status));
	}

	private sealed class PostProbe : PostService
	{
		private readonly string _path;
		public PostProbe(TestScope scope) : base(scope.Services)
		{
			this.DataAccess = scope.Accessor;
			_path = scope.Files.Path;
		}

		protected override string GetContentFilePath(ulong postId, string contentType) => _path;

		public ValueTask<int> UpdateCoreAsync(CancellationToken cancellation)
		{
			var data = DataDictionary.GetDictionary<Post>(Model.Build<Post>(post => post.Content = new string('x', 500)));
			return base.OnUpdateAsync(data, Condition.Equal(nameof(Post.PostId), 1UL), null, new DataUpdateOptions(), cancellation);
		}

		public ValueTask<int> InsertCoreAsync(CancellationToken cancellation, int length = 500)
		{
			var data = DataDictionary.GetDictionary<Post>(Model.Build<Post>(post => post.Content = new string('x', length)));
			var schema = DispatchProxy.Create<ISchema, InvocationProxy>();
			((InvocationProxy)(object)schema).Handler = (_, _) => schema;
			var options = new DataInsertOptions();
			options.Parameters["Thread"] = Model.Build<Models.Thread>(thread => thread.ForumId = 23);
			return base.OnInsertAsync(data, schema, options, cancellation);
		}
	}
}
