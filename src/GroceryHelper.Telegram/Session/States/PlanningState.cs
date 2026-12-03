namespace GroceryHelper.Telegram.Session.States;

public sealed class PlanningState
{
    public List<PlannedLine> Lines { get; set; } = new();
    public int Cursor { get; set; }
    public List<long> Candidates { get; set; } = new();
    public List<string> PendingProducts { get; set; } = new();
    public int? PlanStatusMessageId { get; set; }
    public string? PlanStatusText { get; set; }
    public int SkippedCount { get; set; }
}
