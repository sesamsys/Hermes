using System.Text.Json;
using Hermes.Core;
using Xunit;

namespace Hermes.Tests;

public class ProtocolTests
{
    [Fact]
    public void MethodNamesAreUnique()
    {
        var names = typeof(CoreMethod).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void EventNamesAreUnique()
    {
        var names = typeof(CoreEvent).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void AConversationDecodesFromTheCoresJson()
    {
        const string json = """
            {"id":"t1","name":"Friends","isGroup":true,"unreadCount":3,"lastActivity":1700000000000,
             "participants":[{"id":"1","name":"Anna","avatarURL":"https://x/y.png"}],"requestList":null}
            """;

        var conversation = HermesCore.Decode<Conversation>(JsonDocument.Parse(json).RootElement)!;

        Assert.Equal("t1", conversation.Id);
        Assert.True(conversation.IsGroup);
        Assert.Equal(3, conversation.UnreadCount);
        Assert.Equal("Anna", Assert.Single(conversation.Participants).Name);
        Assert.Null(conversation.RequestList);
        Assert.Null(conversation.QuickEmoji);
    }

    [Fact]
    public void AChatsQuickReactionDecodes()
    {
        // apiThread.QuickEmoji; left out for the default like.
        const string json = """{"id":"t1","quickEmoji":"🔥"}""";

        Assert.Equal("🔥", HermesCore.Decode<Conversation>(JsonDocument.Parse(json).RootElement)!.QuickEmoji);
    }

    [Fact]
    public void FieldsTheClientDoesNotKnowAreIgnored()
    {
        const string json = """{"id":"t1","somethingNew":{"a":1}}""";

        var conversation = HermesCore.Decode<Conversation>(JsonDocument.Parse(json).RootElement);

        Assert.Equal("t1", conversation!.Id);
    }

    [Fact]
    public void MissingEventDataDecodesToNull()
    {
        Assert.Null(HermesCore.Decode<Conversation>(default));
    }
}
