/// <summary>The items in the documentation's samples. A namespace of their own: the templates name them as an app would.</summary>
namespace MyApp
{
    public sealed record Post(int Id, string Title, string Body, bool HasImage = false);

    public sealed record Person(int Id, string Name, string City = "");

    public sealed record ContactRow(string Key, string Text, bool IsHeader);

    public sealed record Photo(int Id, string Url, string Caption, double Height);

    public sealed record Message(int Id, string Text);
}
