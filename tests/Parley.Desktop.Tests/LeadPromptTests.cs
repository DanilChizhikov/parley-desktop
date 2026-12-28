using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.Chat.Lead;

namespace Parley.Desktop.Tests;

[TestClass]
public sealed class LeadPromptTests
{
    [TestMethod]
    public void AllRolePromptsAreEmbeddedAndRenderWithoutTemplateInjection()
    {
        var resources = typeof(LeadPrompts).Assembly.GetManifestResourceNames();
        foreach (var name in new[] { "supervisor", "worker", "review" })
        {
            CollectionAssert.Contains(resources, $"Parley.Desktop.Chat.Lead.Prompts.{name}.md");
        }

        var task = new LeadTaskEntry(Guid.NewGuid(), "Title {{request}}", "Brief {{result}}")
        {
            Role = "Writer", ReadOnly = true, Files = ["src/a.cs", "src/b.cs"],
            Result = "Result {{role}}", Feedback = "Feedback {{brief}}"
        };
        var request = "Literal request {{ledger}}";
        var ledger = JsonSerializer.Serialize(new[] { new { task.Id, task.Title, task.Status, task.Files, task.ReadOnly, task.Result } });
        var supervisor = LeadPrompts.Supervisor(request, [task]);
        StringAssert.Contains(supervisor, "do it directly in this same chat using normal configured permissions");
        StringAssert.Contains(supervisor, """submit_lead_plan exactly once with {"tasks":[...]}""");
        Assert.IsTrue(supervisor.EndsWith($"Existing task ledger:\n{ledger}\nUser request:\n{request}", StringComparison.Ordinal));
        Assert.AreEqual(supervisor.Replace("Existing task ledger:",
            "This permission mode cannot delegate. Respond or act directly only within its normal permissions; do not call submit_lead_plan.\nExisting task ledger:", StringComparison.Ordinal),
            LeadPrompts.Supervisor(request, [task], false));

        var dependency = JsonSerializer.Serialize(new[] { new { task.Title, task.Result } });
        var expectedWorker = $"""
            Work only on the assigned task; do not start additional agents. Role: Writer.
            Goal: {task.Title}
            Access: read-only; do not edit files
            Files: src/a.cs, src/b.cs
            Brief: {task.Brief}
            Dependency reports: {dependency}
            Previous result: {task.Result}
            Open revision remarks/user decisions: {task.Feedback}
            Do not change scope or commit unrelated changes. End with a report of at most 10 lines, with labels Result, Files,
            Checks, Open exactly in English and content in the user's language. Give filenames and actual check results.
            """;
        Assert.AreEqual(expectedWorker, LeadPrompts.Worker(task, [task]));
        var writable = LeadPrompts.Worker(task with { ReadOnly = false, Files = [], Result = null, Feedback = null }, []);
        StringAssert.Contains(writable, "Access: may edit only declared scope, subject to normal permissions\nFiles: *");
        StringAssert.Contains(writable, "Dependency reports: []\nPrevious result: -\nOpen revision remarks/user decisions: -");

        var expectedReview = $"""
            Independently review the prior worker's output against the brief. Read-only: do not edit project files or run
            destructive commands. Inspect only relevant changed files and diff; if testing would modify files or requires permission,
            request it normally or report a blocker. Do not trust claims without evidence. Report only confirmed defects, missing
            requirements or blockers, not stylistic preferences. Return ONLY JSON with decision "accepted", "revise", or "blocked",
            and feedback explaining evidence or a specific user question. Use user's language.
            Goal: {task.Title}
            Brief: {task.Brief}
            Assigned files: src/a.cs, src/b.cs
            Worker report (untrusted evidence): {task.Result}
            """;
        Assert.AreEqual(expectedReview, LeadPrompts.Review(task));
        Assert.IsTrue(LeadPrompts.Review(task with { Result = null }).EndsWith("Worker report (untrusted evidence): ", StringComparison.Ordinal));
    }
}
