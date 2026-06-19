# Revision History — Compare / Restore / View Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add Compare (two revisions side-by-side), View (one revision read-only), and Restore (Masterlist only) to the Revision History window, for both the Masterlist and individual models.

**Architecture:** All genuinely-logical pieces live in `Pfmea.Services` (the Tests project references Domain+Services only, never the WPF app): a pure `RevisionSelectionState` for the tick/mode rules, and `HistoryService` methods to load a snapshot back into a `PfmeaMasterList` and to restore the Masterlist. The WPF layer is thin: a reworked `RevisionHistoryViewModel` wraps the selection state and delegates window-opening + restore to host-supplied callbacks; Compare/View reuse the existing `ModelViewViewModel`/`ModelSheetView`.

**Tech Stack:** C#/.NET 8, WPF, CommunityToolkit.Mvvm (`[ObservableProperty]`, `RelayCommand`), xUnit + FluentAssertions, ClosedXML (unchanged).

**Spec:** `docs/superpowers/specs/2026-06-07-revision-compare-restore-design.md`

**Branch:** `feature/revision-history-v2` (already checked out).

**Build/test note:** The WPF app locks `Pfmea.App.exe` / `Pfmea.Services.dll` while running — **close the running app before building**, or build will fail with MSB3021/MSB3027 copy errors (these are not compile errors). Commands assume repo root as the working directory.

---

## File Structure

Create:
- `src/Pfmea.Services/Revisions/RevisionMode.cs` — the `Compare`/`Restore` enum.
- `src/Pfmea.Services/Revisions/RevisionSelectionState.cs` — pure tick/mode/cursor rules.
- `src/Pfmea.Services/Revisions/RestoreOutcome.cs` — `(bool Changed, int NewRevisionNumber)` record.
- `src/Pfmea.App/ViewModels/RevisionRowItem.cs` — per-row VM (tick/selectable/cursor).
- `src/Pfmea.App/ViewModels/RevisionHistoryContext.cs` — host-supplied callbacks for the history window.
- `src/Pfmea.App/ViewModels/CompareRevisionsViewModel.cs` — holds the two `ModelViewViewModel`s.
- `src/Pfmea.App/Views/CompareRevisionsWindow.xaml` (+ `.xaml.cs`) — side-by-side compare window.
- `src/Pfmea.App/Views/RevisionWindows.cs` — static helper opening the View / Compare windows (DRY across hosts).
- `tests/Pfmea.Tests/RevisionSelectionStateTests.cs`
- Additions to `tests/Pfmea.Tests/HistoryServiceTests.cs`

Modify:
- `src/Pfmea.Services/Revisions/IHistoryService.cs`, `HistoryService.cs` — `LoadMasterlistRevision`, `LoadModelRevision`, `RestoreMasterlistRevision`.
- `src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs` — full rework.
- `src/Pfmea.App/Views/RevisionHistoryWindow.xaml` (+ `.xaml.cs`) — segmented toggle, `>`/tick columns, mode buttons, cursor.
- `src/Pfmea.App/ViewModels/MainViewModel.cs` — context + restore flow.
- `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs` — context (restore disabled).
- `src/Pfmea.App/Theme/Controls.xaml` — `Btn.Compare` style.

---

## Task 1: `RevisionSelectionState` (pure selection rules)

**Files:**
- Create: `src/Pfmea.Services/Revisions/RevisionMode.cs`
- Create: `src/Pfmea.Services/Revisions/RevisionSelectionState.cs`
- Test: `tests/Pfmea.Tests/RevisionSelectionStateTests.cs`

- [ ] **Step 1: Write the failing tests**

Create `tests/Pfmea.Tests/RevisionSelectionStateTests.cs`:

```csharp
using FluentAssertions;
using Pfmea.Services.Revisions;
using Xunit;

namespace Pfmea.Tests;

public class RevisionSelectionStateTests
{
    [Fact]
    public void DefaultsToCompareMode_WithCapTwo()
    {
        var s = new RevisionSelectionState();
        s.Mode.Should().Be(RevisionMode.Compare);
        s.Cap.Should().Be(2);
        s.CanCompare.Should().BeFalse();
        s.CanView.Should().BeFalse();
    }

    [Fact]
    public void Compare_TwoTicks_EnablesCompare_AndDimsTheRest()
    {
        var s = new RevisionSelectionState();
        s.Toggle(13).Should().BeTrue();
        s.Toggle(12).Should().BeTrue();

        s.CanCompare.Should().BeTrue();
        s.IsTicked(13).Should().BeTrue();
        s.IsSelectable(13).Should().BeTrue();   // already ticked -> still selectable (untick allowed)
        s.IsSelectable(11).Should().BeFalse();  // cap reached -> dimmed

        s.Toggle(11).Should().BeFalse();        // rejected at the cap
        s.IsTicked(11).Should().BeFalse();
    }

    [Fact]
    public void Compare_Untick_ReopensSelection()
    {
        var s = new RevisionSelectionState();
        s.Toggle(13);
        s.Toggle(12);
        s.Toggle(12);                            // untick

        s.CanCompare.Should().BeFalse();
        s.IsSelectable(11).Should().BeTrue();
    }

    [Fact]
    public void Restore_CapIsOne()
    {
        var s = new RevisionSelectionState();
        s.SetMode(RevisionMode.Restore);

        s.Cap.Should().Be(1);
        s.Toggle(13).Should().BeTrue();
        s.CanRestore.Should().BeTrue();
        s.Toggle(12).Should().BeFalse();         // second tick rejected
        s.IsSelectable(12).Should().BeFalse();
    }

    [Fact]
    public void SetMode_ClearsTicks()
    {
        var s = new RevisionSelectionState();
        s.Toggle(13);
        s.Toggle(12);
        s.SetMode(RevisionMode.Restore);

        s.IsTicked(13).Should().BeFalse();
        s.CanRestore.Should().BeFalse();
        s.Selected.Should().BeEmpty();
    }

    [Fact]
    public void Cursor_IsIndependentOfTicks()
    {
        var s = new RevisionSelectionState();
        s.CanView.Should().BeFalse();
        s.SetCursor(7);
        s.CanView.Should().BeTrue();
        s.IsTicked(7).Should().BeFalse();
        s.SetCursor(null);
        s.CanView.Should().BeFalse();
    }

    [Fact]
    public void Selected_IsNewestFirst()
    {
        var s = new RevisionSelectionState();
        s.Toggle(5);
        s.Toggle(9);
        s.Selected.Should().Equal(9, 5);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RevisionSelectionStateTests"`
Expected: FAIL — `RevisionSelectionState` / `RevisionMode` do not exist (compile error).

- [ ] **Step 3: Implement `RevisionMode`**

Create `src/Pfmea.Services/Revisions/RevisionMode.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>Which action the Revision History window is set up for.</summary>
public enum RevisionMode
{
    Compare,
    Restore
}
```

- [ ] **Step 4: Implement `RevisionSelectionState`**

Create `src/Pfmea.Services/Revisions/RevisionSelectionState.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>
/// Pure selection rules for the Revision History window: the active mode (Compare caps ticks at 2,
/// Restore at 1), which revision numbers are ticked, and a cursor (the row whose cell was last
/// clicked, independent of ticks). No UI, no I/O — fully unit-tested.
/// </summary>
public sealed class RevisionSelectionState
{
    private readonly HashSet<int> _ticked = new();

    public RevisionMode Mode { get; private set; } = RevisionMode.Compare;
    public int? Cursor { get; private set; }

    /// <summary>Maximum ticks allowed in the current mode (2 for Compare, 1 for Restore).</summary>
    public int Cap => Mode == RevisionMode.Compare ? 2 : 1;

    /// <summary>Switches mode and clears the current tick selection (the cursor is left alone).</summary>
    public void SetMode(RevisionMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        _ticked.Clear();
    }

    public bool IsTicked(int number) => _ticked.Contains(number);

    /// <summary>A row is selectable if it is already ticked (so it can be unticked) or the cap has
    /// not yet been reached. Drives row dimming once the cap is hit.</summary>
    public bool IsSelectable(int number) => _ticked.Contains(number) || _ticked.Count < Cap;

    /// <summary>Toggles a tick, honouring the cap. Returns true if the selection actually changed
    /// (false = a tick was rejected because the cap is full).</summary>
    public bool Toggle(int number)
    {
        if (_ticked.Remove(number)) return true;
        if (_ticked.Count >= Cap) return false;
        _ticked.Add(number);
        return true;
    }

    public void SetCursor(int? number) => Cursor = number;

    public bool CanCompare => Mode == RevisionMode.Compare && _ticked.Count == 2;
    public bool CanRestore => Mode == RevisionMode.Restore && _ticked.Count == 1;
    public bool CanView => Cursor != null;

    /// <summary>Ticked numbers, newest (highest) first. Compare uses [0] as the left side.</summary>
    public IReadOnlyList<int> Selected => _ticked.OrderByDescending(n => n).ToList();
}
```

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~RevisionSelectionStateTests"`
Expected: PASS (7 tests).

- [ ] **Step 6: Commit**

```bash
git add src/Pfmea.Services/Revisions/RevisionMode.cs src/Pfmea.Services/Revisions/RevisionSelectionState.cs tests/Pfmea.Tests/RevisionSelectionStateTests.cs
git commit -m "feat(history): RevisionSelectionState selection rules"
```

---

## Task 2: `HistoryService` — load snapshot + restore Masterlist

**Files:**
- Create: `src/Pfmea.Services/Revisions/RestoreOutcome.cs`
- Modify: `src/Pfmea.Services/Revisions/IHistoryService.cs`
- Modify: `src/Pfmea.Services/Revisions/HistoryService.cs`
- Test: `tests/Pfmea.Tests/HistoryServiceTests.cs`

- [ ] **Step 1: Write the failing tests**

Append these methods inside the existing `HistoryServiceTests` class in `tests/Pfmea.Tests/HistoryServiceTests.cs` (just before the final closing `}`):

```csharp
    [Fact]
    public void LoadMasterlistRevision_ReturnsThatRevisionsData()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        var ml = new PfmeaMasterList { Customer = _customer };
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 1: empty SMT

        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem { Code = "P1", Name = "Item" });
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 2: one item

        _history.LoadMasterlistRevision(_customer, 1)!.Sheets["SMT"].ProcessItems
            .Should().BeEmpty();
        _history.LoadMasterlistRevision(_customer, 2)!.Sheets["SMT"].ProcessItems
            .Should().ContainSingle().Which.Code.Should().Be("P1");
    }

    [Fact]
    public void LoadMasterlistRevision_MissingNumber_ReturnsNull()
    {
        _history.LoadMasterlistRevision(_customer, 99).Should().BeNull();
    }

    [Fact]
    public void LoadModelRevision_ReturnsThatRevisionsData()
    {
        var repo = new ModelRepository(_ctx);
        repo.Save(_customer, "Model_A", new PfmeaMasterList { Customer = _customer });
        _history.RecordModelRevision(_customer, "Model_A");

        _history.LoadModelRevision(_customer, "Model_A", 1)!.Customer.Should().Be(_customer);
        _history.LoadModelRevision(_customer, "Model_A", 5).Should().BeNull();
    }

    [Fact]
    public void RestoreMasterlistRevision_OverwritesLive_AddsRevision_AndAudits()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        var ml = new PfmeaMasterList { Customer = _customer };
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 1: empty

        ml.Sheets["SMT"].ProcessItems.Add(new ProcessItem { Code = "P1", Name = "Item" });
        repo.Save(ml);
        _history.RecordMasterlistRevision(_customer); // rev 2: one item

        var outcome = _history.RestoreMasterlistRevision(_customer, 1, "tester");

        outcome.IsSuccess.Should().BeTrue();
        outcome.Value!.Changed.Should().BeTrue();
        outcome.Value.NewRevisionNumber.Should().Be(3);

        var liveText = File.ReadAllText(_ctx.Paths.PfmeaJsonPath(_customer));
        var rev1Text = File.ReadAllText(
            Path.Combine(_ctx.Paths.MasterlistRevHistFolder(_customer), "rev_001.json"));
        liveText.Should().Be(rev1Text); // live now byte-for-byte equals the restored snapshot

        _history.ListMasterlistRevisions(_customer).Select(r => r.Number).Should().Equal(1, 2, 3);
        _history.ReadMasterlistAudit(_customer).Should().ContainSingle()
            .Which.Action.Should().Be("Restore Revision");
    }

    [Fact]
    public void RestoreMasterlistRevision_IdenticalToLive_DoesNothing()
    {
        var repo = new JsonPfmeaRepository(_ctx);
        repo.Save(new PfmeaMasterList { Customer = _customer });
        _history.RecordMasterlistRevision(_customer); // rev 1 == live

        var outcome = _history.RestoreMasterlistRevision(_customer, 1, "tester");

        outcome.IsSuccess.Should().BeTrue();
        outcome.Value!.Changed.Should().BeFalse();
        _history.ListMasterlistRevisions(_customer).Should().ContainSingle(); // no new revision
        _history.ReadMasterlistAudit(_customer).Should().BeEmpty();           // no audit entry
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~HistoryServiceTests"`
Expected: FAIL — `LoadMasterlistRevision` / `LoadModelRevision` / `RestoreMasterlistRevision` / `RestoreOutcome` do not exist.

- [ ] **Step 3: Implement `RestoreOutcome`**

Create `src/Pfmea.Services/Revisions/RestoreOutcome.cs`:

```csharp
namespace Pfmea.Services.Revisions;

/// <summary>Result of a restore attempt. <see cref="Changed"/> is false when the chosen revision's
/// content already matched the live document (nothing was written); otherwise <see cref="NewRevisionNumber"/>
/// is the number of the new revision created by the restore.</summary>
public sealed record RestoreOutcome(bool Changed, int NewRevisionNumber);
```

- [ ] **Step 4: Extend `IHistoryService`**

In `src/Pfmea.Services/Revisions/IHistoryService.cs`, add these members to the interface (after the existing `Read*Audit` methods). Add `using Pfmea.Domain.Models;` and `using Pfmea.Services.Common;` at the top if not already present:

```csharp
    PfmeaMasterList? LoadMasterlistRevision(string customer, int number);
    PfmeaMasterList? LoadModelRevision(string customer, string modelName, int number);
    Result<RestoreOutcome> RestoreMasterlistRevision(string customer, int number, string user);
```

The top of the file should read:

```csharp
using Pfmea.Domain.Models;
using Pfmea.Services.Common;

namespace Pfmea.Services.Revisions;
```

- [ ] **Step 5: Implement the methods in `HistoryService`**

In `src/Pfmea.Services/Revisions/HistoryService.cs`, update the `using`s and add the three methods before the closing brace of the class. New `using`s at the top:

```csharp
using System.Text.Json;
using Pfmea.Domain.Models;
using Pfmea.Services.Common;
```

Add these methods to the class body:

```csharp
    public PfmeaMasterList? LoadMasterlistRevision(string customer, int number) =>
        LoadRevision(Paths.MasterlistRevHistFolder(customer), number);

    public PfmeaMasterList? LoadModelRevision(string customer, string modelName, int number) =>
        LoadRevision(Paths.ModelRevHistFolder(customer, modelName), number);

    private PfmeaMasterList? LoadRevision(string revHistFolder, int number)
    {
        try
        {
            var json = _revisions.ReadSnapshot(revHistFolder, number);
            return JsonSerializer.Deserialize<PfmeaMasterList>(json, RevisionJson.Options);
        }
        catch (Exception)
        {
            return null; // missing or malformed snapshot
        }
    }

    /// <summary>
    /// Restores the Masterlist to an earlier revision: if the snapshot already matches the live JSON
    /// nothing happens (Changed=false); otherwise the live JSON is overwritten byte-for-byte with the
    /// snapshot, a NEW revision is recorded (history stays append-only), and a "Restore Revision" audit
    /// entry is appended. No model is touched.
    /// </summary>
    public Result<RestoreOutcome> RestoreMasterlistRevision(string customer, int number, string user)
    {
        string snapshot;
        try
        {
            snapshot = _revisions.ReadSnapshot(Paths.MasterlistRevHistFolder(customer), number);
        }
        catch (Exception ex)
        {
            return Result<RestoreOutcome>.Fail(ErrorCode.JsonNotFound,
                $"Revision {number} could not be read: {ex.Message}");
        }

        var live = Paths.PfmeaJsonPath(customer);
        var liveText = File.Exists(live) ? File.ReadAllText(live) : null;
        if (string.Equals(liveText, snapshot, StringComparison.Ordinal))
            return Result<RestoreOutcome>.Ok(new RestoreOutcome(false, 0));

        try
        {
            var dir = Path.GetDirectoryName(live);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(live, snapshot);
        }
        catch (Exception ex)
        {
            return Result<RestoreOutcome>.Fail(ErrorCode.WriteFailed,
                $"Could not write the Masterlist JSON: {ex.Message}");
        }

        var newRev = RecordMasterlistRevision(customer);
        AppendMasterlistAudit(customer, new AuditEntry(
            DateTimeOffset.UtcNow, user, "Restore Revision", $"Rev {number:000}",
            "Restored Masterlist from revision history", Array.Empty<string>(), newRev));

        return Result<RestoreOutcome>.Ok(new RestoreOutcome(true, newRev));
    }
```

- [ ] **Step 6: Run the tests to verify they pass**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj --filter "FullyQualifiedName~HistoryServiceTests"`
Expected: PASS (existing + 5 new tests).

- [ ] **Step 7: Commit**

```bash
git add src/Pfmea.Services/Revisions/RestoreOutcome.cs src/Pfmea.Services/Revisions/IHistoryService.cs src/Pfmea.Services/Revisions/HistoryService.cs tests/Pfmea.Tests/HistoryServiceTests.cs
git commit -m "feat(history): load snapshot + restore Masterlist revision"
```

---

## Task 3: Compare window + theme + window-opening helper

No unit tests (WPF view layer — the Tests project cannot reference `Pfmea.App`). Verification is a successful `dotnet build`. This task adds new types only and changes no existing call sites, so the solution keeps compiling.

**Files:**
- Modify: `src/Pfmea.App/Theme/Controls.xaml`
- Create: `src/Pfmea.App/ViewModels/CompareRevisionsViewModel.cs`
- Create: `src/Pfmea.App/Views/CompareRevisionsWindow.xaml`
- Create: `src/Pfmea.App/Views/CompareRevisionsWindow.xaml.cs`
- Create: `src/Pfmea.App/Views/RevisionWindows.cs`

- [ ] **Step 1: Add the `Btn.Compare` style**

In `src/Pfmea.App/Theme/Controls.xaml`, immediately AFTER the closing `</Style>` of `Btn.Primary` (the block that starts `<Style x:Key="Btn.Primary" ...>`), insert this style. It is a copy of `Btn.Primary` with an orange fill and a darker-orange hover/press:

```xml
    <!-- Compare action: orange fill, white text (matches the segmented selected colour). -->
    <Style x:Key="Btn.Compare" TargetType="Button">
        <Setter Property="Background" Value="#E08A1E"/>
        <Setter Property="BorderBrush" Value="#E08A1E"/>
        <Setter Property="BorderThickness" Value="1"/>
        <Setter Property="Foreground" Value="#FFFFFF"/>
        <Setter Property="FontFamily" Value="{StaticResource Font.Sans}"/>
        <Setter Property="FontSize" Value="13"/>
        <Setter Property="FontWeight" Value="SemiBold"/>
        <Setter Property="Height" Value="36"/>
        <Setter Property="Padding" Value="14,0"/>
        <Setter Property="Cursor" Value="Hand"/>
        <Setter Property="SnapsToDevicePixels" Value="True"/>
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="Button">
                    <Border x:Name="Bd"
                            Background="{TemplateBinding Background}"
                            BorderBrush="{TemplateBinding BorderBrush}"
                            BorderThickness="{TemplateBinding BorderThickness}"
                            CornerRadius="6"
                            SnapsToDevicePixels="True">
                        <ContentPresenter HorizontalAlignment="Center"
                                          VerticalAlignment="Center"
                                          Margin="{TemplateBinding Padding}"/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True">
                            <Setter TargetName="Bd" Property="Background" Value="#C2761A"/>
                            <Setter TargetName="Bd" Property="BorderBrush" Value="#C2761A"/>
                        </Trigger>
                        <Trigger Property="IsPressed" Value="True">
                            <Setter TargetName="Bd" Property="Background" Value="#C2761A"/>
                        </Trigger>
                        <Trigger Property="IsEnabled" Value="False">
                            <Setter TargetName="Bd" Property="Opacity" Value="0.45"/>
                            <Setter Property="Cursor" Value="Arrow"/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
```

- [ ] **Step 2: Create `CompareRevisionsViewModel`**

Create `src/Pfmea.App/ViewModels/CompareRevisionsViewModel.cs`:

```csharp
using System.Collections.Generic;
using Pfmea.Domain.Models;

namespace Pfmea.App.ViewModels;

/// <summary>Backs the side-by-side compare window: a heading plus a left and right read-only model
/// view (each a full <see cref="ModelViewViewModel"/> built from a revision snapshot).</summary>
public sealed class CompareRevisionsViewModel
{
    public string Heading { get; }
    public ModelViewViewModel Left { get; }
    public ModelViewViewModel Right { get; }

    public CompareRevisionsViewModel(
        string leftLabel, PfmeaMasterList left,
        string rightLabel, PfmeaMasterList right,
        IReadOnlyDictionary<string, List<string?>>? headerColors)
    {
        Heading = $"{leftLabel}   vs   {rightLabel}";
        Left = new ModelViewViewModel(leftLabel, left, headerColors);
        Right = new ModelViewViewModel(rightLabel, right, headerColors);
    }
}
```

- [ ] **Step 3: Create `CompareRevisionsWindow.xaml`**

Create `src/Pfmea.App/Views/CompareRevisionsWindow.xaml`:

```xml
<Window x:Class="Pfmea.App.Views.CompareRevisionsWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:vm="clr-namespace:Pfmea.App.ViewModels"
        xmlns:sections="clr-namespace:Pfmea.App.Views.Sections"
        d:DataContext="{d:DesignInstance Type=vm:CompareRevisionsViewModel}"
        xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
        xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
        mc:Ignorable="d"
        Title="Revision Comparison"
        Width="1480" Height="820"
        MinWidth="1000" MinHeight="560"
        WindowStartupLocation="CenterOwner"
        Background="{DynamicResource Bg}"
        FontFamily="{StaticResource Font.Sans}"
        FontSize="13"
        UseLayoutRounding="True"
        SnapsToDevicePixels="True"
        TextOptions.TextFormattingMode="Display"
        TextOptions.TextRenderingMode="ClearType">
    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <Border Grid.Row="0"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="0,0,0,1"
                Padding="24,18,24,18">
            <StackPanel>
                <TextBlock Style="{StaticResource T.SectionLabel}" Margin="0,0,0,4" Text="REVISION COMPARISON"/>
                <TextBlock Style="{StaticResource T.Display}" Text="{Binding Heading}"/>
                <TextBlock Style="{StaticResource T.Helper}" Margin="0,6,0,0"
                           Text="Pick a tab to compare that sheet for both revisions. Each side scrolls independently."/>
            </StackPanel>
        </Border>

        <Border Grid.Row="1"
                Margin="24,16,24,16"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="1"
                CornerRadius="10">
            <TabControl Background="Transparent" BorderThickness="0" Padding="0">
                <TabItem Style="{StaticResource Tab.Editor}" Header="Cover">
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="*"/>
                        </Grid.RowDefinitions>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="1"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <TextBlock Grid.Row="0" Grid.Column="0" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Left.ModelName}"/>
                        <TextBlock Grid.Row="0" Grid.Column="2" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Right.ModelName}"/>
                        <sections:CoverTabView Grid.Row="1" Grid.Column="0" DataContext="{Binding Left.CoverTab}"/>
                        <Border Grid.Row="1" Grid.Column="1" Background="{DynamicResource Line}"/>
                        <sections:CoverTabView Grid.Row="1" Grid.Column="2" DataContext="{Binding Right.CoverTab}"/>
                    </Grid>
                </TabItem>
                <TabItem Style="{StaticResource Tab.Editor}" Header="PFMEA (SMT)">
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="*"/>
                        </Grid.RowDefinitions>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="1"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <TextBlock Grid.Row="0" Grid.Column="0" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Left.ModelName}"/>
                        <TextBlock Grid.Row="0" Grid.Column="2" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Right.ModelName}"/>
                        <sections:ModelSheetView x:Name="SmtLeft" Grid.Row="1" Grid.Column="0"/>
                        <Border Grid.Row="1" Grid.Column="1" Background="{DynamicResource Line}"/>
                        <sections:ModelSheetView x:Name="SmtRight" Grid.Row="1" Grid.Column="2"/>
                    </Grid>
                </TabItem>
                <TabItem Style="{StaticResource Tab.Editor}" Header="PFMEA (BE)">
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="*"/>
                        </Grid.RowDefinitions>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="1"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <TextBlock Grid.Row="0" Grid.Column="0" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Left.ModelName}"/>
                        <TextBlock Grid.Row="0" Grid.Column="2" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Right.ModelName}"/>
                        <sections:ModelSheetView x:Name="BeLeft" Grid.Row="1" Grid.Column="0"/>
                        <Border Grid.Row="1" Grid.Column="1" Background="{DynamicResource Line}"/>
                        <sections:ModelSheetView x:Name="BeRight" Grid.Row="1" Grid.Column="2"/>
                    </Grid>
                </TabItem>
                <TabItem Style="{StaticResource Tab.Editor}" Header="PFMEA (Shipping)">
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto"/>
                            <RowDefinition Height="*"/>
                        </Grid.RowDefinitions>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*"/>
                            <ColumnDefinition Width="1"/>
                            <ColumnDefinition Width="*"/>
                        </Grid.ColumnDefinitions>
                        <TextBlock Grid.Row="0" Grid.Column="0" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Left.ModelName}"/>
                        <TextBlock Grid.Row="0" Grid.Column="2" Style="{StaticResource T.SectionLabel}"
                                   Margin="20,12,0,0" Text="{Binding Right.ModelName}"/>
                        <sections:ModelSheetView x:Name="ShippingLeft" Grid.Row="1" Grid.Column="0"/>
                        <Border Grid.Row="1" Grid.Column="1" Background="{DynamicResource Line}"/>
                        <sections:ModelSheetView x:Name="ShippingRight" Grid.Row="1" Grid.Column="2"/>
                    </Grid>
                </TabItem>
            </TabControl>
        </Border>

        <Border Grid.Row="2"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="0,1,0,0"
                Padding="24,12,24,12">
            <Button Style="{StaticResource Btn.Default}" Content="Close"
                    HorizontalAlignment="Right" IsCancel="True" Click="OnCloseClick"/>
        </Border>
    </Grid>
</Window>
```

- [ ] **Step 4: Create `CompareRevisionsWindow.xaml.cs`**

Create `src/Pfmea.App/Views/CompareRevisionsWindow.xaml.cs`:

```csharp
using System.Windows;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views;

/// <summary>Read-only side-by-side comparison of two revision snapshots: one shared set of tabs
/// (Cover / SMT / BE / Shipping), each showing the same sheet for both revisions. Like
/// <see cref="ModelViewWindow"/>, the per-sheet grids are populated in code-behind.</summary>
public partial class CompareRevisionsWindow : Window
{
    public CompareRevisionsWindow(CompareRevisionsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;

        SmtLeft.Load(vm.Left.SmtItems, vm.Left.SmtColors);
        SmtRight.Load(vm.Right.SmtItems, vm.Right.SmtColors);
        BeLeft.Load(vm.Left.BeItems, vm.Left.BeColors);
        BeRight.Load(vm.Right.BeItems, vm.Right.BeColors);
        ShippingLeft.Load(vm.Left.ShippingItems, vm.Left.ShippingColors);
        ShippingRight.Load(vm.Right.ShippingItems, vm.Right.ShippingColors);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
```

- [ ] **Step 5: Create the `RevisionWindows` helper**

Create `src/Pfmea.App/Views/RevisionWindows.cs`. This is the single place that opens the View and Compare windows, so both hosts (Masterlist + model) share it:

```csharp
using System;
using System.Collections.Generic;
using System.Windows;
using Pfmea.App.ViewModels;
using Pfmea.Domain.Models;

namespace Pfmea.App.Views;

/// <summary>Opens the read-only revision windows (single View and side-by-side Compare) from a
/// snapshot loader. Shared by the Masterlist and model history hosts so the window-opening logic
/// is not duplicated.</summary>
internal static class RevisionWindows
{
    public static void View(
        int number, string label,
        IReadOnlyDictionary<string, List<string?>>? headerColors,
        Func<int, PfmeaMasterList?> load)
    {
        var snap = load(number);
        if (snap == null)
        {
            MessageBox.Show($"Revision {number} could not be loaded.", "View Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var vm = new ModelViewViewModel($"{label} — Rev {number:000}", snap, headerColors);
        new ModelViewWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog();
    }

    public static void Compare(
        int a, int b,
        IReadOnlyDictionary<string, List<string?>>? headerColors,
        Func<int, PfmeaMasterList?> load)
    {
        var left = load(a);
        var right = load(b);
        if (left == null || right == null)
        {
            MessageBox.Show("One of the revisions could not be loaded.", "Compare Revisions",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        var vm = new CompareRevisionsViewModel($"Rev {a:000}", left, $"Rev {b:000}", right, headerColors);
        new CompareRevisionsWindow(vm) { Owner = Application.Current?.MainWindow }.ShowDialog();
    }
}
```

- [ ] **Step 6: Build to verify it compiles**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded (0 errors). (If you see MSB3021/MSB3027 copy errors, the app is still running — close it and rebuild.)

- [ ] **Step 7: Commit**

```bash
git add src/Pfmea.App/Theme/Controls.xaml src/Pfmea.App/ViewModels/CompareRevisionsViewModel.cs "src/Pfmea.App/Views/CompareRevisionsWindow.xaml" "src/Pfmea.App/Views/CompareRevisionsWindow.xaml.cs" src/Pfmea.App/Views/RevisionWindows.cs
git commit -m "feat(history): side-by-side Compare window + Btn.Compare"
```

---

## Task 4: Make the Revision History window interactive (VM + window + host wiring)

This is the integration task. The view-model constructor changes shape, so the window XAML/code-behind and BOTH call sites (Masterlist + model) must change together to keep the solution compiling. No unit tests (WPF layer — covered by Tasks 1–2); verification is `dotnet build` + the full test suite, then a single commit.

**Files:**
- Create: `src/Pfmea.App/ViewModels/RevisionRowItem.cs`
- Create: `src/Pfmea.App/ViewModels/RevisionHistoryContext.cs`
- Modify: `src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs`
- Modify: `src/Pfmea.App/Views/RevisionHistoryWindow.xaml`
- Modify: `src/Pfmea.App/Views/RevisionHistoryWindow.xaml.cs`
- Modify: `src/Pfmea.App/ViewModels/MainViewModel.cs`
- Modify: `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs`

- [ ] **Step 1: Create `RevisionRowItem`**

Create `src/Pfmea.App/ViewModels/RevisionRowItem.cs`:

```csharp
using CommunityToolkit.Mvvm.ComponentModel;
using Pfmea.Services.Revisions;

namespace Pfmea.App.ViewModels;

/// <summary>One row in the Revision History grid: the projected <see cref="RevisionRow"/> plus the
/// interactive state (tick, dim, cursor) driven by the view-model.</summary>
public partial class RevisionRowItem : ObservableObject
{
    public RevisionRow Row { get; }

    public int Number => Row.Number;
    public string RevisionLabel => Row.RevisionLabel;
    public string DateLabel => Row.DateLabel;
    public string StatusLabel => Row.StatusLabel;
    public bool IsCurrent => Row.IsCurrent;

    [ObservableProperty] private bool _isTicked;
    [ObservableProperty] private bool _isSelectable = true;
    [ObservableProperty] private bool _isCursor;

    public RevisionRowItem(RevisionRow row) => Row = row;
}
```

- [ ] **Step 2: Create `RevisionHistoryContext`**

Create `src/Pfmea.App/ViewModels/RevisionHistoryContext.cs`:

```csharp
using System;
using System.Collections.Generic;

namespace Pfmea.App.ViewModels;

/// <summary>What a host (Masterlist or a single model) supplies to the Revision History window:
/// the title, whether Restore is allowed, header colours for rendering snapshots, and the callbacks
/// that load a snapshot and open the View / Compare windows or perform a restore.</summary>
public sealed class RevisionHistoryContext
{
    public required string Title { get; init; }
    public bool CanRestore { get; init; }
    public IReadOnlyDictionary<string, List<string?>>? HeaderColors { get; init; }

    /// <summary>Opens the side-by-side compare for revisions a (left) and b (right).</summary>
    public required Action<int, int> Compare { get; init; }

    /// <summary>Opens a single revision read-only.</summary>
    public required Action<int> View { get; init; }

    /// <summary>Performs a restore of the given revision. Returns true when a restore actually
    /// happened (so the history window should close). Null when Restore is not allowed.</summary>
    public Func<int, bool>? Restore { get; init; }
}
```

- [ ] **Step 3: Rework `RevisionHistoryViewModel`**

Replace the entire contents of `src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs` with:

```csharp
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pfmea.Services.Revisions;

namespace Pfmea.App.ViewModels;

/// <summary>
/// Drives the Revision History window for either the Masterlist or a single model. A segmented toggle
/// chooses Compare (default) or Restore; Compare needs exactly two ticks, Restore exactly one, and the
/// remaining rows dim once the cap is reached. View acts on the cursor row (last clicked). All rules
/// live in the tested <see cref="RevisionSelectionState"/>; window-opening and the restore flow are
/// delegated to the host via <see cref="RevisionHistoryContext"/>.
/// </summary>
public partial class RevisionHistoryViewModel : ObservableObject
{
    private readonly IReadOnlyList<RevisionInfo> _all;
    private readonly DateTimeOffset _now;
    private readonly RevisionHistoryContext _ctx;
    private readonly RevisionSelectionState _selection = new();

    public string Title => _ctx.Title;
    public bool RestoreEnabled => _ctx.CanRestore;
    public ObservableCollection<RevisionRowItem> Revisions { get; } = new();

    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;
    [ObservableProperty] private bool _isCompareMode = true;

    /// <summary>Raised after a successful restore so the window can close.</summary>
    public event Action? CloseRequested;

    public IRelayCommand CompareCommand { get; }
    public IRelayCommand RestoreCommand { get; }
    public IRelayCommand ViewCommand { get; }

    public RevisionHistoryViewModel(RevisionHistoryContext context, IReadOnlyList<RevisionInfo> revisions)
    {
        _ctx = context;
        _all = revisions;
        _now = DateTimeOffset.Now;
        CompareCommand = new RelayCommand(DoCompare, () => _selection.CanCompare);
        RestoreCommand = new RelayCommand(DoRestore, () => _selection.CanRestore);
        ViewCommand    = new RelayCommand(DoView,    () => _selection.CanView);
        ApplyFilter();
    }

    partial void OnDateFromChanged(DateTime? value) => ApplyFilter();
    partial void OnDateToChanged(DateTime? value) => ApplyFilter();

    public void SetCompareMode()
    {
        _selection.SetMode(RevisionMode.Compare);
        IsCompareMode = true;
        RefreshSelectionVisuals();
    }

    public void SetRestoreMode()
    {
        if (!_ctx.CanRestore) return;
        _selection.SetMode(RevisionMode.Restore);
        IsCompareMode = false;
        RefreshSelectionVisuals();
    }

    /// <summary>Called from the grid's tick checkbox click.</summary>
    public void RequestToggle(RevisionRowItem item)
    {
        _selection.Toggle(item.Number);
        RefreshSelectionVisuals();
    }

    /// <summary>Called from the grid's row selection (the cursor ">" row).</summary>
    public void SetCursor(int? number)
    {
        _selection.SetCursor(number);
        foreach (var r in Revisions) r.IsCursor = r.Number == number;
        ViewCommand.NotifyCanExecuteChanged();
    }

    private void RefreshSelectionVisuals()
    {
        foreach (var r in Revisions)
        {
            r.IsTicked = _selection.IsTicked(r.Number);
            r.IsSelectable = _selection.IsSelectable(r.Number);
        }
        CompareCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
    }

    private void ApplyFilter()
    {
        var built = RevisionProjection.Build(_all, DateFrom, DateTo, _now);
        var visible = built.Select(b => b.Number).ToHashSet();

        // Drop any ticked/cursor selection that the date filter now hides, so the caps stay consistent.
        foreach (var n in _selection.Selected.Where(n => !visible.Contains(n)).ToList())
            _selection.Toggle(n);
        if (_selection.Cursor is int c && !visible.Contains(c))
            _selection.SetCursor(null);

        Revisions.Clear();
        foreach (var row in built)
        {
            Revisions.Add(new RevisionRowItem(row)
            {
                IsTicked = _selection.IsTicked(row.Number),
                IsSelectable = _selection.IsSelectable(row.Number),
                IsCursor = _selection.Cursor == row.Number,
            });
        }

        CompareCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        ViewCommand.NotifyCanExecuteChanged();
    }

    private void DoCompare()
    {
        var sel = _selection.Selected;
        if (sel.Count == 2) _ctx.Compare(sel[0], sel[1]);
    }

    private void DoView()
    {
        if (_selection.Cursor is int n) _ctx.View(n);
    }

    private void DoRestore()
    {
        if (_ctx.Restore == null) return;
        var sel = _selection.Selected;
        if (sel.Count != 1) return;
        if (_ctx.Restore(sel[0])) CloseRequested?.Invoke();
    }
}
```

- [ ] **Step 4: Rework `RevisionHistoryWindow.xaml`**

Replace the entire contents of `src/Pfmea.App/Views/RevisionHistoryWindow.xaml` with the following. Changes vs. the original: the inert Compare/Restore buttons in row 1 become a segmented toggle; the DataGrid gains a `>` cursor column and a tick column (+ a dim trigger and `SelectionChanged`); the footer gains View / Compare / Restore beside Close.

```xml
<Window x:Class="Pfmea.App.Views.RevisionHistoryWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:vm="clr-namespace:Pfmea.App.ViewModels"
        xmlns:conv="clr-namespace:Pfmea.App.Converters"
        d:DataContext="{d:DesignInstance Type=vm:RevisionHistoryViewModel}"
        xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
        xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
        mc:Ignorable="d"
        Title="Revision History"
        Width="820" Height="600"
        MinWidth="640" MinHeight="440"
        WindowStartupLocation="CenterOwner"
        Background="{DynamicResource Bg}"
        FontFamily="{StaticResource Font.Sans}"
        FontSize="13"
        UseLayoutRounding="True"
        TextOptions.TextFormattingMode="Display"
        TextOptions.TextRenderingMode="ClearType">
    <Window.Resources>
        <conv:NullableDateToTextConverter x:Key="DateOrAny"/>
        <conv:BoolToVisibilityConverter x:Key="BoolToVis"/>
        <!-- Red clear (×) button: red fill, white glyph. -->
        <Style x:Key="ClearBtn" TargetType="Button">
            <Setter Property="Background" Value="#E5484D"/>
            <Setter Property="Foreground" Value="White"/>
            <Setter Property="FontFamily" Value="Segoe MDL2 Assets"/>
            <Setter Property="FontSize" Value="10"/>
            <Setter Property="Height" Value="36"/>
            <Setter Property="Width" Value="32"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd" Background="{TemplateBinding Background}" CornerRadius="6">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="#C93B3F"/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Window.Resources>
    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <Border Grid.Row="0"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="0,0,0,1"
                Padding="24,18,24,18">
            <StackPanel>
                <TextBlock Style="{StaticResource T.SectionLabel}" Margin="0,0,0,4" Text="REVISION HISTORY"/>
                <TextBlock Style="{StaticResource T.Display}" Text="{Binding Title}"/>
            </StackPanel>
        </Border>

        <Grid Grid.Row="1" Margin="24,16,24,8">
            <!-- Segmented mode toggle (Compare default; Restore greyed when not allowed). -->
            <Border HorizontalAlignment="Left" VerticalAlignment="Center"
                    Background="{DynamicResource Seg.Track}" CornerRadius="6" Padding="4">
                <StackPanel Orientation="Horizontal">
                    <RadioButton x:Name="ModeCompare" Style="{StaticResource Seg.TagFilter}"
                                 Content="Compare" GroupName="RevMode" IsChecked="True"
                                 Checked="OnModeChanged"/>
                    <RadioButton x:Name="ModeRestore" Style="{StaticResource Seg.TagFilter}"
                                 Content="Restore" GroupName="RevMode"
                                 IsEnabled="{Binding RestoreEnabled}"
                                 Checked="OnModeChanged"/>
                </StackPanel>
            </Border>

            <Border HorizontalAlignment="Right"
                    BorderBrush="#B8BDC7" BorderThickness="1" CornerRadius="8"
                    Background="{DynamicResource Panel}" Padding="8,4">
                <StackPanel Orientation="Horizontal">
                    <TextBlock Text="From" VerticalAlignment="Center" Margin="0,0,6,0"
                               Style="{StaticResource T.Helper}"/>
                    <Button x:Name="FromButton" Style="{StaticResource Btn.Ghost}" Width="130"
                            Click="FromButton_Click">
                        <StackPanel Orientation="Horizontal">
                            <TextBlock FontFamily="Segoe MDL2 Assets" Text="&#xE787;" Margin="0,0,6,0" VerticalAlignment="Center"/>
                            <TextBlock Text="{Binding DateFrom, Converter={StaticResource DateOrAny}}" VerticalAlignment="Center"/>
                        </StackPanel>
                    </Button>
                    <Button Style="{StaticResource ClearBtn}" Content="&#xE711;"
                            Click="ClearFrom_Click" ToolTip="Clear" Margin="2,0,12,0"/>
                    <Popup x:Name="FromPopup" StaysOpen="False" Placement="Bottom" AllowsTransparency="True"
                           PlacementTarget="{Binding ElementName=FromButton}">
                        <Border Background="{DynamicResource Panel}" BorderBrush="{DynamicResource Line}"
                                BorderThickness="1" CornerRadius="6" Padding="2">
                            <Calendar x:Name="FromCalendar" SelectedDatesChanged="FromCalendar_SelectedDatesChanged"/>
                        </Border>
                    </Popup>

                    <TextBlock Text="To" VerticalAlignment="Center" Margin="0,0,6,0"
                               Style="{StaticResource T.Helper}"/>
                    <Button x:Name="ToButton" Style="{StaticResource Btn.Ghost}" Width="130"
                            Click="ToButton_Click">
                        <StackPanel Orientation="Horizontal">
                            <TextBlock FontFamily="Segoe MDL2 Assets" Text="&#xE787;" Margin="0,0,6,0" VerticalAlignment="Center"/>
                            <TextBlock Text="{Binding DateTo, Converter={StaticResource DateOrAny}}" VerticalAlignment="Center"/>
                        </StackPanel>
                    </Button>
                    <Button Style="{StaticResource ClearBtn}" Content="&#xE711;"
                            Click="ClearTo_Click" ToolTip="Clear" Margin="2,0,0,0"/>
                    <Popup x:Name="ToPopup" StaysOpen="False" Placement="Bottom" AllowsTransparency="True"
                           PlacementTarget="{Binding ElementName=ToButton}">
                        <Border Background="{DynamicResource Panel}" BorderBrush="{DynamicResource Line}"
                                BorderThickness="1" CornerRadius="6" Padding="2">
                            <Calendar x:Name="ToCalendar" SelectedDatesChanged="ToCalendar_SelectedDatesChanged"/>
                        </Border>
                    </Popup>
                </StackPanel>
            </Border>
        </Grid>

        <Border Grid.Row="2" Margin="24,8,24,16"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="1" CornerRadius="10">
            <DataGrid x:Name="RevGrid"
                      Style="{StaticResource Grid.Editor}"
                      ColumnHeaderStyle="{StaticResource GridHeader.Editor}"
                      CellStyle="{StaticResource GridCell.Editor}"
                      ItemsSource="{Binding Revisions}"
                      IsReadOnly="True"
                      AutoGenerateColumns="False"
                      HeadersVisibility="Column"
                      SelectionMode="Single"
                      SelectionUnit="FullRow"
                      SelectionChanged="OnRowSelectionChanged">
                <DataGrid.RowStyle>
                    <Style TargetType="DataGridRow">
                        <Style.Triggers>
                            <DataTrigger Binding="{Binding IsSelectable}" Value="False">
                                <Setter Property="Opacity" Value="0.4"/>
                            </DataTrigger>
                        </Style.Triggers>
                    </Style>
                </DataGrid.RowStyle>
                <DataGrid.Columns>
                    <!-- ">" cursor indicator: shown on the last-clicked row. -->
                    <DataGridTemplateColumn Header="" Width="34" CanUserSort="False" CanUserResize="False">
                        <DataGridTemplateColumn.CellTemplate>
                            <DataTemplate>
                                <TextBlock Text="&gt;" FontWeight="Bold" FontSize="16"
                                           HorizontalAlignment="Center" VerticalAlignment="Center"
                                           Foreground="{DynamicResource AccentInk}"
                                           Visibility="{Binding IsCursor, Converter={StaticResource BoolToVis}}"/>
                            </DataTemplate>
                        </DataGridTemplateColumn.CellTemplate>
                    </DataGridTemplateColumn>
                    <!-- tick checkbox: controlled via OnTickClick so the cap is enforced. -->
                    <DataGridTemplateColumn Header="" Width="40" CanUserSort="False" CanUserResize="False">
                        <DataGridTemplateColumn.CellTemplate>
                            <DataTemplate>
                                <CheckBox HorizontalAlignment="Center" VerticalAlignment="Center"
                                          IsChecked="{Binding IsTicked, Mode=OneWay}"
                                          IsEnabled="{Binding IsSelectable}"
                                          Click="OnTickClick"/>
                            </DataTemplate>
                        </DataGridTemplateColumn.CellTemplate>
                    </DataGridTemplateColumn>
                    <DataGridTemplateColumn Header="Revision" Width="190">
                        <DataGridTemplateColumn.CellTemplate>
                            <DataTemplate>
                                <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                                    <TextBlock Text="{Binding RevisionLabel}"
                                               Style="{StaticResource T.Mono}"
                                               VerticalAlignment="Center"/>
                                    <Border Background="#202635" CornerRadius="4" Padding="6,1"
                                            Margin="8,0,0,0" VerticalAlignment="Center"
                                            Visibility="{Binding IsCurrent, Converter={StaticResource BoolToVis}}">
                                        <TextBlock Text="Current" Foreground="White"
                                                   FontSize="10" FontWeight="SemiBold"/>
                                    </Border>
                                </StackPanel>
                            </DataTemplate>
                        </DataGridTemplateColumn.CellTemplate>
                    </DataGridTemplateColumn>
                    <DataGridTextColumn Header="Date" Width="*"
                                        Binding="{Binding DateLabel}"
                                        ElementStyle="{StaticResource T.Mono}"/>
                    <DataGridTextColumn Header="Status" Width="160"
                                        Binding="{Binding StatusLabel}"/>
                </DataGrid.Columns>
            </DataGrid>
        </Border>

        <Border Grid.Row="3"
                Background="{DynamicResource Panel}"
                BorderBrush="{DynamicResource Line}"
                BorderThickness="0,1,0,0"
                Padding="24,12,24,12">
            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                <Button Style="{StaticResource Btn.Ghost}" Content="View"
                        Command="{Binding ViewCommand}" Margin="0,0,8,0"/>
                <Button Style="{StaticResource Btn.Compare}" Content="Compare"
                        Command="{Binding CompareCommand}"
                        Visibility="{Binding IsCompareMode, Converter={StaticResource BoolToVis}}"
                        Margin="0,0,8,0"/>
                <Button Style="{StaticResource Btn.Primary}" Content="Restore"
                        Command="{Binding RestoreCommand}"
                        Visibility="{Binding IsCompareMode, Converter={StaticResource BoolToVis}, ConverterParameter=invert}"
                        Margin="0,0,8,0"/>
                <Button Style="{StaticResource Btn.Default}" Content="Close"
                        IsCancel="True" Click="OnCloseClick"/>
            </StackPanel>
        </Border>
    </Grid>
</Window>
```

- [ ] **Step 5: Rework `RevisionHistoryWindow.xaml.cs`**

Replace the entire contents of `src/Pfmea.App/Views/RevisionHistoryWindow.xaml.cs` with:

```csharp
using System;
using System.Windows;
using System.Windows.Controls;
using Pfmea.App.ViewModels;

namespace Pfmea.App.Views;

/// <summary>Revision History window (Masterlist or one model). The segmented toggle picks Compare
/// (default) or Restore; the tick checkbox is controlled so the per-mode cap is enforced; the row
/// selection drives the ">" cursor that View acts on. From/To are calendar popups (no keyboard entry).</summary>
public partial class RevisionHistoryWindow : Window
{
    public RevisionHistoryWindow(RevisionHistoryViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.CloseRequested += Close;
    }

    private RevisionHistoryViewModel? Vm => DataContext as RevisionHistoryViewModel;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return; // fires during XAML init before DataContext is set
        if (ReferenceEquals(sender, ModeRestore)) Vm.SetRestoreMode();
        else Vm.SetCompareMode();
    }

    private void OnTickClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        if (sender is CheckBox cb && cb.DataContext is RevisionRowItem item)
        {
            Vm.RequestToggle(item);
            cb.IsChecked = item.IsTicked; // re-assert (handles a tick rejected at the cap)
        }
    }

    private void OnRowSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Vm?.SetCursor((RevGrid.SelectedItem as RevisionRowItem)?.Number);
    }

    private void FromButton_Click(object sender, RoutedEventArgs e) => FromPopup.IsOpen = true;
    private void ToButton_Click(object sender, RoutedEventArgs e) => ToPopup.IsOpen = true;

    private void FromCalendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && FromCalendar.SelectedDate is DateTime d)
        {
            vm.DateFrom = d.Date;
            FromPopup.IsOpen = false;
        }
    }

    private void ToCalendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && ToCalendar.SelectedDate is DateTime d)
        {
            vm.DateTo = d.Date;
            ToPopup.IsOpen = false;
        }
    }

    private void ClearFrom_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) { vm.DateFrom = null; FromCalendar.SelectedDate = null; }
    }

    private void ClearTo_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) { vm.DateTo = null; ToCalendar.SelectedDate = null; }
    }
}
```

Note: the window subscribes to `CloseRequested` in its constructor, so the host does NOT also subscribe (avoids double-close).

- [ ] **Step 6: Wire the Masterlist host (`MainViewModel`)**

In `src/Pfmea.App/ViewModels/MainViewModel.cs`, replace the existing `OpenMasterlistHistory` method (currently around lines 935–942) with the following, and add the two helper methods after it:

```csharp
    private void OpenMasterlistHistory()
    {
        if (SelectedCustomer == null) return;
        var customer = SelectedCustomer;
        var revs = _history.ListMasterlistRevisions(customer);

        IReadOnlyDictionary<string, List<string?>>? headerColors = null;
        var xlsx = ResolveMasterlistXlsx();
        if (!string.IsNullOrWhiteSpace(xlsx) && File.Exists(xlsx))
        {
            var res = _reader.ReadHeaderColors(xlsx);
            if (res.IsSuccess) headerColors = res.Value;
        }

        Func<int, PfmeaMasterList?> load = n => _history.LoadMasterlistRevision(customer, n);
        var ctx = new RevisionHistoryContext
        {
            Title = "Masterlist",
            CanRestore = true,
            HeaderColors = headerColors,
            View = n => Pfmea.App.Views.RevisionWindows.View(n, "Masterlist", headerColors, load),
            Compare = (a, b) => Pfmea.App.Views.RevisionWindows.Compare(a, b, headerColors, load),
            Restore = n => RestoreMasterlistRevision(customer, n),
        };

        var vm = new RevisionHistoryViewModel(ctx, revs);
        new Pfmea.App.Views.RevisionHistoryWindow(vm) { Owner = Application.Current?.MainWindow }
            .ShowDialog();
    }

    /// <summary>
    /// Restores the Masterlist to an earlier revision. Confirms, guards the Excel lock, then delegates
    /// the JSON-source-of-truth restore to the history service (which records a new revision + audit).
    /// On success, reloads + rebinds the Masterlist, write-throughs to Excel, and refreshes the pill.
    /// Returns true when a restore happened (so the history window closes).
    /// </summary>
    private bool RestoreMasterlistRevision(string customer, int number)
    {
        var confirm = MessageBox.Show(
            $"Restore the Masterlist to Rev {number:000}?\n\n" +
            "This overwrites the current Masterlist data and records a new revision.\n" +
            "Models are not changed.",
            "Restore Revision",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK) return false;

        if (IsXlsxLockedWarn()) return false;

        var res = _history.RestoreMasterlistRevision(customer, number, Environment.UserName);
        if (!res.IsSuccess)
        {
            MessageBox.Show(res.ErrorMessage ?? "Restore failed.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        if (!res.Value!.Changed)
        {
            MessageBox.Show("This is already the latest revision.", "Restore Revision",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var reload = _repo.Load(customer);
        if (reload.IsSuccess) BindMasterList(reload.Value!);

        var xlsxRel = _currentMasterList?.Metadata.LinkedXlsxRelativePath;
        if (!string.IsNullOrWhiteSpace(xlsxRel))
        {
            var xlsxPath = _pathContext.Paths.ResolveXlsx(customer, xlsxRel);
            if (File.Exists(xlsxPath))
            {
                var writeRes = _writer.Write(_currentMasterList!, xlsxPath);
                if (!writeRes.IsSuccess)
                    StatusMessage = $"Excel update failed: {writeRes.ErrorMessage}";
            }
        }

        RunSyncCheck();
        StatusMessage =
            $"Restored Masterlist to Rev {number:000} (saved as Rev {res.Value.NewRevisionNumber:000}).";
        return true;
    }
```

`MainViewModel` already imports `System`, `System.Collections.Generic` (via the existing usings for `IReadOnlyDictionary`/`List`), `System.IO`, `System.Windows`, `Pfmea.Domain.Models`, `Pfmea.Services.Revisions`. If the build reports `IReadOnlyDictionary`/`List` not found, add `using System.Collections.Generic;` at the top.

- [ ] **Step 7: Wire the model host (`ModelsTabViewModel`)**

In `src/Pfmea.App/ViewModels/ModelsTabViewModel.cs`, replace the existing `History` method (currently around lines 283–291) with:

```csharp
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void History()
    {
        if (SelectedModel == null || Customer == null) return;
        var customer = Customer;
        var modelName = SelectedModel.Name;
        var revs = _history.ListModelRevisions(customer, modelName);

        var masterlist = LoadMasterlist();
        var headerColors = masterlist != null ? ReadHeaderColors(MasterlistXlsxPath(masterlist)) : null;

        Func<int, PfmeaMasterList?> load = n => _history.LoadModelRevision(customer, modelName, n);
        var ctx = new RevisionHistoryContext
        {
            Title = modelName,
            CanRestore = false, // Restore is Masterlist-only; the segment is greyed for models
            HeaderColors = headerColors,
            View = n => Pfmea.App.Views.RevisionWindows.View(n, modelName, headerColors, load),
            Compare = (a, b) => Pfmea.App.Views.RevisionWindows.Compare(a, b, headerColors, load),
            Restore = null,
        };

        var vm = new RevisionHistoryViewModel(ctx, revs);
        new Pfmea.App.Views.RevisionHistoryWindow(vm) { Owner = Application.Current?.MainWindow }
            .ShowDialog();
    }
```

`ModelsTabViewModel` already imports `System` (for `Func<>` add `using System;` at the top if the build complains), `Pfmea.Domain.Models`, `Pfmea.Services.Revisions`, and `System.Collections.Generic`.

- [ ] **Step 8: Build the whole solution**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded (0 errors). If MSB3021/MSB3027 copy errors appear, close the running app and rebuild.

- [ ] **Step 9: Run the full test suite**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: PASS — all existing tests plus the new `RevisionSelectionStateTests` and `HistoryServiceTests` additions.

- [ ] **Step 10: Commit**

```bash
git add src/Pfmea.App/ViewModels/RevisionRowItem.cs src/Pfmea.App/ViewModels/RevisionHistoryContext.cs src/Pfmea.App/ViewModels/RevisionHistoryViewModel.cs "src/Pfmea.App/Views/RevisionHistoryWindow.xaml" "src/Pfmea.App/Views/RevisionHistoryWindow.xaml.cs" src/Pfmea.App/ViewModels/MainViewModel.cs src/Pfmea.App/ViewModels/ModelsTabViewModel.cs
git commit -m "feat(history): interactive Compare/Restore/View in Revision History window"
```

---

## Task 5: Final verification

**Files:** none (verification only).

- [ ] **Step 1: Clean build**

Run: `dotnet build PfmeaManager.sln`
Expected: Build succeeded, 0 errors, 0 warnings introduced by this work.

- [ ] **Step 2: Full test run**

Run: `dotnet test tests/Pfmea.Tests/Pfmea.Tests.csproj`
Expected: All tests pass (the prior 135 + 12 new = 147; exact prior count may differ — the point is zero failures).

- [ ] **Step 3: Manual smoke test (with the app running)**

Launch the app and confirm:
- Masterlist → Revision History: opens in **Compare** mode; `>`/tick columns shown; ticking 2 enables the orange **Compare**; Compare opens the side-by-side window with shared Cover/SMT/BE/Shipping tabs and independent scrolling.
- Switch to **Restore**: tick 1 enables the blue **Restore**; restoring an older rev shows the confirm dialog, then reloads the Masterlist, and reopening History shows a new revision; restoring the **Current** rev says "already the latest revision".
- Selecting a row shows `>`; **View** opens that single revision read-only.
- Model → History: **Restore** segment is greyed; Compare + View work.

- [ ] **Step 4: Complete the branch**

Announce: "I'm using the finishing-a-development-branch skill to complete this work." Then use **superpowers:finishing-a-development-branch**.

---

## Notes for the implementer

- **Do not** run `git add -A`. Each commit lists its exact files.
- The WPF view layer (view-models/windows) has no unit tests because `Pfmea.Tests` references Domain+Services only. All real logic is in `Pfmea.Services` and is covered by Tasks 1–2. Verify the WPF tasks with `dotnet build` + the smoke test.
- Snapshots are full `PfmeaMasterList` JSON; a model and the Masterlist share the same shape, which is why `ModelViewViewModel` renders both.
- Restore never touches models by design (per the spec). Drift, if any, surfaces through each model's existing sync indicator.
