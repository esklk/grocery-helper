namespace GroceryHelper.Core.Persistence;

public interface IAuthorizationStore
{
    bool IsUserAuthorized(long userId);
    IReadOnlyList<long> GetAuthorizedUsers();
    bool IsEnrollmentBlocked(long userId);
    bool IsEnrollmentPending(long userId);
    void BeginEnrollment(long userId);
    int RecordEnrollmentFailure(long userId);
    void RegisterUser(long userId);
}
