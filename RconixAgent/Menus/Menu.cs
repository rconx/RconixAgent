namespace RconixAgent.Menus;

/// <summary>
/// A screen of a center menu: a title, an optional line of detail under it, and the items to choose from.
/// </summary>
/// <param name="Title">The heading of the screen, as plain text.</param>
/// <param name="Items">The items, in order; a screen without items shows <paramref name="EmptyText"/>.</param>
/// <param name="Subtitle">Plain text under the title, e.g. what is about to be done; one line per "\n".</param>
/// <param name="EmptyText">Shown in place of the items when there are none; a generic text in the player's language
/// if null.</param>
/// <param name="TextInput">Makes the screen wait for text: the player's next chat message, other than a chat
/// command, is passed to it on the main game thread instead of being shown in chat.</param>
public sealed record Menu(string Title, IReadOnlyList<MenuItem> Items, string? Subtitle = null,
    string? EmptyText = null, Action<string>? TextInput = null);

/// <summary>
/// An item of a menu screen.
/// </summary>
/// <param name="Text">The label, as plain text.</param>
/// <param name="Select">Runs on the main game thread when the player selects the item.</param>
public sealed record MenuItem(string Text, Action Select);
