using System;
using System.IO;
using System.Linq;
using BLML.Phase1Foundation.DependencyGraph;
using BLML.Phase1Foundation.ProjectModel;
using Xunit;

namespace BLML.Tests;

public class Phase1DependencyAnalyzerTests
{
    private const string UtilModule = """
        Attribute VB_Name = "MUtil"
        Option Explicit
        Public Const MAX_ITEMS As Long = 10, MIN_ITEMS = 1
        Const HIDDEN_CONST = 5
        Public g_Counter As Long
        Global g_Name As String, g_Items(10) As Long
        Private m_Secret As Long
        Public Enum ColorKind
            ckRed = 1
            ckBlue
        End Enum
        Public Declare Function GetTickCount Lib "kernel32" () As Long

        Public Function Helper(ByVal x As Long) As Long
            Dim localOnly As Long
            Helper = x + 1
        End Function

        Sub ImplicitPublic()
        End Sub

        Private Sub HiddenHelper()
        End Sub
        """;

    private const string FooClass = """
        VERSION 1.0 CLASS
        BEGIN
          MultiUse = -1  'True
        END
        Attribute VB_Name = "CFoo"
        Option Explicit
        Public Function Run() As Long
            Run = Helper(MAX_ITEMS)
        End Function
        """;

    private const string BarClass = """
        VERSION 1.0 CLASS
        BEGIN
          MultiUse = -1  'True
        END
        Attribute VB_Name = "CBar"
        Option Explicit
        Implements CFoo
        Private Function CFoo_Run() As Long
            CFoo_Run = ckBlue
        End Function
        """;

    // Only member accesses, comments, strings and private names of MUtil: no dependencies.
    private const string QuxClass = """
        VERSION 1.0 CLASS
        BEGIN
          MultiUse = -1  'True
        END
        Attribute VB_Name = "CQux"
        Option Explicit
        ' Helper and CFoo are only mentioned in this comment
        Rem g_Counter too
        Public Sub Work(obj As Object, rs As Object)
            Dim s As String
            s = "CBar MUtil Helper"
            obj.Helper 1
            With obj
                .g_Counter = 2
            End With
            s = rs!MAX_ITEMS
            HiddenHelper
            Debug.Print HIDDEN_CONST + m_Secret + &HFF
        End Sub
        """;

    private const string DisplayControl = """
        VERSION 5.00
        Begin VB.UserControl UCDisplay
           ClientHeight    =   600
        End
        Attribute VB_Name = "UCDisplay"
        Option Explicit
        """;

    private const string MainForm = """
        VERSION 5.00
        Begin VB.Form frmMain
           Caption         =   "Main"
           Begin Demo.UCDisplay display1
              Height          =   600
           End
           Begin VB.CommandButton cmdGo
              Caption         =   "Go"
           End
        End
        Attribute VB_Name = "frmMain"
        Attribute VB_PredeclaredId = True
        Option Explicit
        Private m_Bar As CBar

        Private Sub cmdGo_Click()
            Set m_Bar = _
                New CBar
            g_Counter = g_Counter + 1
        End Sub
        """;

    [Fact]
    public void BuildDependencyGraph_WithProjectDirectory_PopulatesDependsOn()
    {
        var folder = CreateProjectFolder();

        var graph = new DependencyAnalyzer().BuildDependencyGraph(CreateProject(), folder);

        Assert.Empty(graph["MUtil"].DependsOn);
        Assert.Equal(new[] { "MUtil" }, graph["CFoo"].DependsOn);
        Assert.Equal(new[] { "CFoo", "MUtil" }, graph["CBar"].DependsOn.OrderBy(n => n));
        Assert.Empty(graph["CQux"].DependsOn);
        Assert.Empty(graph["UCDisplay"].DependsOn);
        Assert.Equal(new[] { "CBar", "MUtil", "UCDisplay" }, graph["frmMain"].DependsOn.OrderBy(n => n));
        Assert.Empty(graph["OLE Automation"].DependsOn);
    }

    [Fact]
    public void BuildDependencyGraph_WithoutProjectDirectory_OnlyCreatesNodes()
    {
        CreateProjectFolder();

        var graph = new DependencyAnalyzer().BuildDependencyGraph(CreateProject());

        Assert.Equal(7, graph.Count);
        Assert.All(graph.Values, node => Assert.Empty(node.DependsOn));
    }

    [Fact]
    public void TopologicalSort_PutsDependenciesBeforeDependents()
    {
        var folder = CreateProjectFolder();
        var analyzer = new DependencyAnalyzer();
        var graph = analyzer.BuildDependencyGraph(CreateProject(), folder);

        var order = analyzer.Metadata_GetTopologicalSort(graph);

        Assert.Equal(graph.Count, order.Count);
        foreach (var node in graph.Values)
        {
            foreach (var dependency in node.DependsOn)
            {
                Assert.True(order.IndexOf(dependency) < order.IndexOf(node.Name),
                    $"{dependency} should come before {node.Name} in [{string.Join(", ", order)}]");
            }
        }
        Assert.Empty(analyzer.DetectCircularDependencies(graph));
    }

    [Fact]
    public void CircularReferences_AreDetected()
    {
        var folder = CreateTempFolder();
        File.WriteAllText(Path.Combine(folder, "CA.cls"), "Attribute VB_Name = \"CA\"\nPrivate m_B As CB\n");
        File.WriteAllText(Path.Combine(folder, "CB.cls"), "Attribute VB_Name = \"CB\"\nPrivate m_A As CA\n");
        var project = new VB6Project();
        project.Classes.Add("CA.cls");
        project.Classes.Add("CB.cls");
        var analyzer = new DependencyAnalyzer();

        var graph = analyzer.BuildDependencyGraph(project, folder);

        Assert.Equal(new[] { "CB" }, graph["CA"].DependsOn);
        Assert.Equal(new[] { "CA" }, graph["CB"].DependsOn);
        Assert.NotEmpty(analyzer.DetectCircularDependencies(graph));
        Assert.Empty(analyzer.Metadata_GetTopologicalSort(graph));
    }

    private static VB6Project CreateProject()
    {
        var project = new VB6Project { Name = "Demo" };
        project.Modules.Add("MUtil.bas");
        project.Classes.Add("CFoo.cls");
        project.Classes.Add("CBar.cls");
        project.Classes.Add("CQux.cls");
        project.Forms.Add("frmMain.frm");
        project.UserControls.Add("UCDisplay.ctl");
        project.References.Add(new VB6Reference { Guid = "{00020430-0000-0000-C000-000000000046}", Description = "OLE Automation" });
        return project;
    }

    private static string CreateProjectFolder()
    {
        var folder = CreateTempFolder();
        File.WriteAllText(Path.Combine(folder, "MUtil.bas"), UtilModule);
        File.WriteAllText(Path.Combine(folder, "CFoo.cls"), FooClass);
        File.WriteAllText(Path.Combine(folder, "CBar.cls"), BarClass);
        File.WriteAllText(Path.Combine(folder, "CQux.cls"), QuxClass);
        File.WriteAllText(Path.Combine(folder, "UCDisplay.ctl"), DisplayControl);
        File.WriteAllText(Path.Combine(folder, "frmMain.frm"), MainForm);
        return folder;
    }

    private static string CreateTempFolder()
    {
        var path = Path.Combine(Path.GetTempPath(), "BLML.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
