namespace GroceryHelper.Data;

public interface IUpdateReceiptStore
{
    bool TryMarkUpdateProcessed(long updateId);
}
