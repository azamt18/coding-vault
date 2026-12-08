using System;
using System.Net.Http;
using System.Threading.Tasks;
using CloudServices.Interfaces;
using Microsoft.Extensions.Logging;

namespace AsyncAwait.Task2.CodeReviewChallenge.Models.Support;

public class ManualAssistant : IAssistant
{
    private readonly ISupportService _supportService;
    private readonly ILogger<ManualAssistant> _logger;

    public ManualAssistant(ISupportService supportService, ILogger<ManualAssistant> logger)
    {
        _supportService = supportService ?? throw new ArgumentNullException(nameof(supportService));
        _logger = logger;
    }

    public async Task<string> RequestAssistanceAsync(string requestInfo)
    {
        try
        {
            await _supportService.RegisterSupportRequestAsync(requestInfo);
            return await _supportService.GetSupportInfoAsync(requestInfo);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "support request failed for {RequestInfo}", requestInfo);
            
            // this does nothing useful: it queues work to the pool for a constant string.
            // return await Task.Run(async () =>
            //     await Task.FromResult("Failed to register assistance request. Please try later."));

            return "Failed to register assistance request. Please try later";
        }
    }
}
