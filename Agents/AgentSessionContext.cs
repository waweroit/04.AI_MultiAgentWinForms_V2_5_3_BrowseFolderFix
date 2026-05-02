using System;
using System.Collections.Generic;
using Microsoft.Extensions.AI;

namespace MultiAgentOllamaWinForms.Agents;

public sealed class AgentSessionContext
{
    private readonly List<ChatMessage> _messages = new();
    public string SessionId { get; private set; } = Guid.NewGuid().ToString("N");
    public void Reset() { _messages.Clear(); SessionId = Guid.NewGuid().ToString("N"); }
    public void Add(ChatMessage message) => _messages.Add(message);
    public IReadOnlyList<ChatMessage> Snapshot() => _messages.ToArray();
}
