using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

using Zongsoft.Data;
using Zongsoft.Data.Transactions;
using Zongsoft.Discussions.Models;
using Zongsoft.Discussions.Services;

namespace Zongsoft.Discussions.Tests;

public class MessageContentTest
{
	[Theory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public async Task Message_ExternalWriteFollowsRootDecision(bool update, bool commit)
	{
		await using var scope = new TestScope();
		await using var root = new Transaction();
		scope.Calls.Handler = (method, _) =>
		{
			Assert.Equal(update ? "UpdateAsync" : "InsertAsync", method.Name);
			Assert.Same(root.Context, TransactionContext.Current.Root);
			return TestRecords.Reply(1);
		};

		var cancellation = TestContext.Current.CancellationToken;
		Assert.Equal(1, await new MessageProbe(scope).WriteAsync(update, cancellation));
		Assert.Equal(["OpenAsync"], scope.Files.Calls);
		Assert.Equal(new string('x', 500), scope.Files.Content);

		if(commit)
			await root.CommitAsync(cancellation);
		else
			await root.RollbackAsync(cancellation);

		Assert.Equal<string>(commit ? ["OpenAsync"] : ["OpenAsync", "DeleteAsync"], scope.Files.Calls);
	}

	[Theory]
	[InlineData(2, false)]
	[InlineData(2, true)]
	[InlineData(0, false)]
	[InlineData(null, false)]
	public async Task Send_CommitsOnlyAfterRecipientsAreWritten(int? rows, bool singlePass)
	{
		await using var scope = new TestScope();
		scope.Login(42);
		var parser = DispatchProxy.Create<ISchemaParser, InvocationProxy>();
		((InvocationProxy)(object)parser).Handler = (_, _) => null;
		var failure = new InvalidOperationException();
		var message = Model.Build<Message>(item => item.Content = new string('m', 500));
		TransactionContext root = null;
		scope.Calls.Handler = (method, args) =>
		{
			switch(method.Name)
			{
				case "get_Schema":
					return parser;
				case "InsertAsync":
					root = TransactionContext.Current.Root;
					Assert.Equal(scope.Files.Path, message.Content);
					message.MessageId = 88;
					return TestRecords.Reply(1);
				case "InsertManyAsync":
					Assert.NotNull(root);
					Assert.Same(root, TransactionContext.Current);
					Assert.Equal(TransactionStatus.Active, root.Status);
					var recipients = Assert.IsAssignableFrom<IEnumerable<UserMessage>>(args[0]);
					Assert.Equal([new UserMessage(12, 88), new UserMessage(13, 88)], recipients);
					return rows.HasValue ? TestRecords.Reply(rows.Value) : TestRecords.Failure<int>(failure);
				default:
					throw new InvalidOperationException(method.Name);
			}
		};

		var service = new MessageProbe(scope);
		var users = new Queue<uint>([12, 13]);
		var operation = service.SendAsync(message, singlePass ? Dequeue() : users, TestContext.Current.CancellationToken);

		if(rows.HasValue)
			Assert.Equal(rows.Value, await operation);
		else
			Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => operation.AsTask()));

		Assert.Equal(rows > 0 ? TransactionStatus.Committed : TransactionStatus.Aborted, root.Status);
		Assert.Equal<string>(rows > 0 ? ["OpenAsync"] : ["OpenAsync", "DeleteAsync"], scope.Files.Calls);
		Assert.Null(Transaction.Current);

		IEnumerable<uint> Dequeue()
		{
			while(users.TryDequeue(out var user))
				yield return user;
		}
	}

	[Fact]
	public async Task Send_EmptyRecipientsSkipMessageAndFile()
	{
		await using var scope = new TestScope();
		scope.Calls.Handler = (method, _) => throw new InvalidOperationException(method.Name);
		var message = Model.Build<Message>(item => item.Content = new string('m', 500));

		Assert.Equal(0, await new MessageProbe(scope).SendAsync(message, [], TestContext.Current.CancellationToken));
		Assert.Empty(scope.Files.Calls);
	}

	[Fact]
	public async Task Message_CancellationWhileWritingCleansUpBeforeDispatch()
	{
		await using var scope = new TestScope();
		using var cancellation = new CancellationTokenSource();
		var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		scope.Files.WriteRelease = release.Task;
		var writes = 0;
		scope.Calls.Handler = (_, _) => { writes++; return TestRecords.Reply(1); };
		var operation = new MessageProbe(scope).WriteAsync(false, cancellation.Token).AsTask();

		try
		{
			await scope.Files.Writing.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
			cancellation.Cancel();
		}
		finally { release.TrySetResult(); }

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
		Assert.Equal(0, writes);
		Assert.Equal(["OpenAsync", "DeleteAsync"], scope.Files.Calls);
		Assert.Equal(CancellationToken.None, scope.Files.DeleteToken);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Message_ZeroRowsCleansUpTheFile(bool update)
	{
		await using var scope = new TestScope();
		scope.Calls.Handler = (_, _) => TestRecords.Reply(0);

		Assert.Equal(0, await new MessageProbe(scope).WriteAsync(update, TestContext.Current.CancellationToken));
		Assert.Equal(["OpenAsync", "DeleteAsync"], scope.Files.Calls);
	}

	private sealed class MessageProbe : MessageService
	{
		private readonly string _path;

		public MessageProbe(TestScope scope) : base(scope.Services)
		{
			this.DataAccess = scope.Accessor;
			_path = scope.Files.Path;
		}

		protected override string GetContentFilePath(ulong messageId, string contentType) => _path;

		public ValueTask<int> WriteAsync(bool update, CancellationToken cancellation)
		{
			var data = DataDictionary.GetDictionary<Message>(Model.Build<Message>(message => message.Content = new string('x', 500)));
			return update ?
				base.OnUpdateAsync(data, Condition.Equal(nameof(Message.MessageId), 1UL), null, new DataUpdateOptions(), cancellation) :
				base.OnInsertAsync(data, null, new DataInsertOptions(), cancellation);
		}
	}
}
