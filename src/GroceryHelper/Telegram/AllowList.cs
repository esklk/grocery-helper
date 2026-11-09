namespace GroceryHelper.Telegram;

public sealed class AllowList
{
    private readonly HashSet<long> _ids;

    public AllowList(IEnumerable<long> ids) => _ids = ids.ToHashSet();

    public IReadOnlyCollection<long> Ids => _ids;

    public bool IsAllowed(long? userId) => userId is { } id && _ids.Contains(id);
}
