using CommunityToolkit.Mvvm.Messaging;
using Saldo.Presentation.Messages;

namespace Saldo.Presentation.Tests.TestSupport;

/// <summary>Listens for the changes a view model announces to the other pages, from the moment it is made.</summary>
public sealed class Announcements : IRecipient<DataChangedMessage>
{
    public Announcements() => WeakReferenceMessenger.Default.Register(this);

    public List<DataKind> Heard { get; } = [];

    public void Receive(DataChangedMessage message) => Heard.Add(message.Kind);
}
