using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using ShapePath = Avalonia.Controls.Shapes.Path;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Parley.Desktop.PersonalDot;
using Parley.Desktop.PersonalDot.Views;

namespace Parley.Desktop.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PersonalDotGraphTests
{
    [TestMethod]
    public void IndependentTasksShareFirstColumnAndDependenciesProgressHorizontally()
    {
        var first = new DotTaskReport { TaskId = "first" };
        var second = new DotTaskReport { TaskId = "second" };
        var verify = new DotTaskReport { TaskId = "verify", DependsOn = ["first", "second"] };
        var final = new DotTaskReport { TaskId = "final", DependsOn = ["verify"] };
        var layout = new DotGraphLayout();
        layout.Update([final, verify, second, first]);
        Assert.IsNotNull(layout.RootPosition);
        Assert.IsTrue(layout.RootPosition.Value.X < layout.Positions["first"].X);
        Assert.AreEqual(layout.Positions["first"].X, layout.Positions["second"].X);
        Assert.IsTrue(layout.Positions["first"].X < layout.Positions["verify"].X);
        Assert.IsTrue(layout.Positions["verify"].X < layout.Positions["final"].X);
        Assert.AreNotEqual(layout.Positions["first"].Y, layout.Positions["second"].Y);
    }

    [TestMethod]
    public void RootPositionCannotCollideWithReportedTaskIdentityAndFitIncludesRoot()
    {
        var task = new DotTaskReport { TaskId = "lead" };
        var layout = new DotGraphLayout();
        layout.Update([task]);
        var taskPosition = layout.Positions["lead"];
        var movedRoot = new Point(-1200, 180);
        layout.MoveRoot(movedRoot);
        Assert.AreEqual(movedRoot, layout.RootPosition);
        Assert.AreEqual(taskPosition, layout.Positions["lead"]);
        layout.Update([task with { State = "running" }]);
        Assert.AreEqual(movedRoot, layout.RootPosition);
        var viewport = new Size(640, 400);
        var fit = layout.FitView(viewport);
        var rootX = movedRoot.X * fit.Scale + fit.Pan.X;
        var taskRight = (taskPosition.X + DotGraphLayout.NodeWidth) * fit.Scale + fit.Pan.X;
        Assert.IsTrue(rootX >= 0 && taskRight <= viewport.Width);
        layout.Reset([task]);
        Assert.AreNotEqual(movedRoot, layout.RootPosition);
        layout.Update([]);
        Assert.IsNull(layout.RootPosition);
    }

    [TestMethod]
    public void FitIncludesAllNodesInMaximumDependencyChainAndZoomRemainsContinuous()
    {
        var tasks = new DotTaskReport[64];
        for (var index = 0; index < tasks.Length; index++)
        {
            string[] dependencies = index == 0 ? [] : [$"task-{index - 1}"];
            tasks[index] = new DotTaskReport { TaskId = $"task-{index}", DependsOn = dependencies };
        }
        var layout = new DotGraphLayout();
        layout.Update(tasks);
        var viewport = new Size(640, 280);
        var fit = layout.FitView(viewport);
        Assert.IsTrue(fit.Scale > 0 && fit.Scale < DotGraphLayout.NormalMinimumZoom);
        Assert.IsNotNull(layout.RootPosition);
        var positions = layout.Positions.Values.Append(layout.RootPosition.Value);
        foreach (var point in positions)
        {
            var left = point.X * fit.Scale + fit.Pan.X;
            var top = point.Y * fit.Scale + fit.Pan.Y;
            var right = (point.X + DotGraphLayout.NodeWidth) * fit.Scale + fit.Pan.X;
            var bottom = (point.Y + DotGraphLayout.NodeHeight) * fit.Scale + fit.Pan.Y;
            Assert.IsTrue(left >= 0 && top >= 0 && right <= viewport.Width && bottom <= viewport.Height);
        }
        var next = DotGraphLayout.ZoomScale(fit.Scale, 1.18, fit.Scale);
        Assert.AreEqual(fit.Scale * 1.18, next, 0.000001);
        var previous = DotGraphLayout.ZoomScale(next, 1 / 1.18, fit.Scale);
        Assert.AreEqual(fit.Scale, previous, 0.000001);
        Assert.AreEqual(fit.Scale, DotGraphLayout.ZoomScale(fit.Scale, 1 / 1.18, fit.Scale), 0.000001);
        Assert.AreEqual(fit.Scale * 1.18, DotGraphLayout.ZoomScale(fit.Scale, 1.18, 0.25), 0.000001);
    }

    [TestMethod]
    public void DeserializedEquivalentTaskReportsDoNotRequireGraphReconstruction()
    {
        var first = new DotTaskReport { TaskId = "first", State = "completed" };
        var second = new DotTaskReport { TaskId = "second", State = "running" };
        var verify = new DotTaskReport { TaskId = "verify", DependsOn = ["first", "second"], State = "queued" };
        var equivalent = verify with { DependsOn = ["second", "first"] };
        Assert.IsTrue(DotGraphReportPresentation.SameTasks([first, second, verify], [equivalent, second, first]));
        Assert.IsFalse(DotGraphReportPresentation.SameTasks([first, second, verify], [first, second, verify with { DependsOn = ["first"] }]));
        Assert.IsFalse(DotGraphReportPresentation.SameTasks([first, second, verify], [first, second, verify with { State = "review" }]));
        Assert.IsFalse(DotGraphReportPresentation.SameTasks([first, second, verify], [first, second, verify with { Notes = "New report" }]));
    }

    [TestMethod]
    public void ReportedStateDistinguishesWorkingReviewAndCompletedWithoutInferredStatus()
    {
        Assert.IsTrue(DotGraphReportPresentation.IsWorking("running"));
        Assert.IsTrue(DotGraphReportPresentation.IsWorking("review"));
        Assert.IsFalse(DotGraphReportPresentation.IsWorking("completed"));
        Assert.AreEqual("working", DotGraphReportPresentation.TaskStatus("running").Tone);
        Assert.AreEqual("warning", DotGraphReportPresentation.TaskStatus("review").Tone);
        Assert.AreEqual("success", DotGraphReportPresentation.TaskStatus("completed").Tone);
        Assert.AreEqual("muted", DotGraphReportPresentation.RootStatus(null).Tone);
        Assert.AreEqual("working", DotGraphReportPresentation.RootStatus(DotReportStatus.Working).Tone);
    }

    [TestMethod]
    public async Task DragMutatesOnlyIncidentEdgeCoordinatesAndEquivalentReportReusesControls()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(() =>
        {
            var first = new DotTaskReport { TaskId = "first", Title = "First", State = "completed" };
            var second = new DotTaskReport { TaskId = "second", Title = "Second", State = "running" };
            var verify = new DotTaskReport { TaskId = "verify", Title = "Verify", State = "review", DependsOn = ["first"] };
            var graph = new DotGraphView();
            var layout = new DotGraphLayout();
            graph.Show([first, second, verify], layout, DotReportStatus.Working);
            var viewport = graph.Children.OfType<Border>().Single();
            var layers = (Grid)viewport.Child!;
            var transformed = layers.Children.OfType<Grid>().Single();
            var edgeCanvas = transformed.Children.OfType<Canvas>().First();
            var paths = edgeCanvas.Children.OfType<ShapePath>().ToArray();
            Assert.HasCount(3, paths);
            var secondBefore = EdgePoints(paths[1]);
            var firstBefore = EdgePoints(paths[0]);
            var verifyBefore = EdgePoints(paths[2]);
            var position = layout.Positions["first"] + new Vector(20, 30);
            graph.MoveNode("first", position);
            Assert.AreEqual(firstBefore.Start, EdgePoints(paths[0]).Start);
            Assert.AreNotEqual(firstBefore.End, EdgePoints(paths[0]).End);
            Assert.AreEqual(secondBefore, EdgePoints(paths[1]));
            Assert.AreNotEqual(verifyBefore.Start, EdgePoints(paths[2]).Start);
            Assert.AreEqual(verifyBefore.End, EdgePoints(paths[2]).End);
            var equivalent = verify with { DependsOn = ["first"] };
            graph.Show([equivalent, second, first], layout, DotReportStatus.Working);
            Assert.IsTrue(paths.SequenceEqual(edgeCanvas.Children.OfType<ShapePath>()));
            Assert.AreEqual(position, layout.Positions["first"]);
            return Task.FromResult(true);
        }, timeout.Token);
    }

    [TestMethod]
    public async Task EmptyReportAndConversationSwitchReleaseCapturedGraphPointer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await DialogTests.RunAsync(() =>
        {
            var graph = new DotGraphView();
            var task = new DotTaskReport { TaskId = "first", Title = "First", State = "running" };
            var layout = new DotGraphLayout();
            graph.Show([task], layout, DotReportStatus.Working);
            var window = new Window { Width = 640, Height = 440, Content = graph };
            try
            {
                window.Show();
                window.UpdateLayout();
                var viewport = graph.Children.OfType<Border>().Single();
                IPointer? pointer = null;
                viewport.AddHandler(InputElement.PointerPressedEvent, (_, args) => pointer = args.Pointer, RoutingStrategies.Bubble, handledEventsToo: true);
                Point BeginDrag()
                {
                    var point = viewport.TranslatePoint(new Point(12, 12), window)!.Value;
                    window.MouseDown(point, MouseButton.Left);
                    Assert.IsNotNull(pointer);
                    Assert.AreSame(viewport, pointer.Captured);
                    window.MouseMove(point + new Vector(20, 10));
                    return point;
                }

                var original = BeginDrag();
                graph.Show([], layout);
                Assert.IsNull(pointer!.Captured);
                window.MouseUp(original, MouseButton.Left);
                graph.Show([task], layout, DotReportStatus.Working);
                window.UpdateLayout();
                var switched = BeginDrag();
                graph.Show([task], new DotGraphLayout(), DotReportStatus.Working);
                Assert.IsNull(pointer!.Captured);
                window.MouseUp(switched, MouseButton.Left);
                window.UpdateLayout();
                var next = BeginDrag();
                window.MouseUp(next, MouseButton.Left);
                Assert.IsNull(pointer!.Captured);
                return Task.FromResult(true);
            }
            finally { window.Close(); }
        }, timeout.Token);
    }

    private static (Point Start, Point End) EdgePoints(ShapePath path)
    {
        var geometry = (PathGeometry)path.Data!;
        var figure = geometry.Figures![0];
        var curve = (BezierSegment)figure.Segments![0];
        return (figure.StartPoint, curve.Point3);
    }
}
