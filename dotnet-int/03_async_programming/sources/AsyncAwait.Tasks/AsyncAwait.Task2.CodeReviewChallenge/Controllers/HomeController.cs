using System;
using System.Diagnostics;
using System.Threading.Tasks;
using AsyncAwait.Task2.CodeReviewChallenge.Models;
using AsyncAwait.Task2.CodeReviewChallenge.Models.Support;
using AsyncAwait.Task2.CodeReviewChallenge.Services;
using Microsoft.AspNetCore.Mvc;

namespace AsyncAwait.Task2.CodeReviewChallenge.Controllers;

public class HomeController : Controller
{
    private readonly IAssistant _assistant;

    private readonly IPrivacyDataService _privacyDataService;

    public HomeController(IAssistant assistant, IPrivacyDataService privacyDataService)
    {
        _assistant = assistant ?? throw new ArgumentNullException(nameof(assistant));
        _privacyDataService = privacyDataService ?? throw new ArgumentNullException(nameof(privacyDataService));
    }

    public ActionResult Index()
    {
        return View();
    }

    public ActionResult Privacy()
    {
        //  ViewBag.Message = _privacyDataService.GetPrivacyDataAsync().Result; // here is sync-over-async
        ViewBag.Message = _privacyDataService.GetPrivacyData(); 
        return View();
    }

    public async Task<IActionResult> Help()
    {
        /* ConfigureAwait(false) does nothing here
         * ASP.NET Core has no SynchronizationContext, so the continuation resumes on thread-pool thread.
         * it matters when context exists like UI thread in WinForms, WPF, classic ASP.NET request context
         */
        // ViewBag.RequestInfo = await _assistant.RequestAssistanceAsync("guest").ConfigureAwait(false);
        ViewBag.RequestInfo = await _assistant.RequestAssistanceAsync("guest");
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel {RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier});
    }
}
