namespace AsyncAwait.Task2.CodeReviewChallenge.Services;

public interface IPrivacyDataService
{
    // sync-over-async
    // Task<string> GetPrivacyDataAsync();
    string GetPrivacyData();
}
