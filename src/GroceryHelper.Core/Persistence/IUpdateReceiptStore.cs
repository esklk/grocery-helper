namespace GroceryHelper.Core.Persistence;

public interface IUpdateReceiptStore
{
    bool TryMarkUpdateProcessed(long updateId);
}
