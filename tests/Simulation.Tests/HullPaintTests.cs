using System.Linq;
using SpaceAutomationSandbox.Construction;
using SpaceAutomationSandbox.Save;
using Xunit;

namespace SpaceAutomationSandbox.Simulation.Tests;

/// <summary>Hull paint (#152): one picture over the ship, built and repainted at a yard with a Paint Bay.</summary>
public class HullPaintTests
{
    private static readonly PartCatalog Catalog = TestData.Catalog();

    /// <summary>The starter ship with paint: one cell all red, one with a single white pixel.</summary>
    private static ShipDesign Painted()
    {
        var ship = TestData.StarterShip();
        var canvas = new PaintCanvas(PaintLayer.Empty, p => ship.IndexOf(p) >= 0);
        var a = ship.Cells[0].Pos;
        for (var i = 0; i < 256; i++) canvas.Set(a.X * 16 + i % 16, a.Y * 16 + i / 16, 0xCC2222);
        var b = ship.Cells[1].Pos;
        canvas.Set(b.X * 16 + 5, b.Y * 16 + 9, 0xFFFFFF);
        return ship.WithPaint(canvas.Snapshot());
    }

    private static CraftState WithPaintBay(SectorState sector, CraftId yardId)
    {
        var yard = sector.GetCraft(yardId);
        yard.Design = new ShipDesign(yard.Design.Id, yard.Design.Name, yard.Design.Cells.Select((c, i) => c.PartId == "hull" && i == yard.Design.Cells.ToList().FindIndex(x => x.PartId == "hull") ? c with { PartId = SectorState.PaintBayPart } : c));
        return yard;
    }

    [Fact]
    public void Paint_survives_design_files_and_saves_exactly_and_is_small_when_plain()
    {
        var design = Painted();
        Assert.Equal(2, design.Paint.Cells.Count);
        var again = ShipDesign.FromJson(design.ToJson());
        Assert.True(again.Paint.SameAs(design.Paint));
        Assert.Equal(design.ToJson(), again.ToJson());
        var json = design.ToJson();
        Assert.Contains("\"p\": \"1\"", json); // the all-red cell is one palette index, not 256 pixels
        Assert.DoesNotContain("paint", TestData.StarterShip().ToJson()); // nothing written for an unpainted design
    }

    [Fact]
    public void Paint_goes_only_on_parts_and_snapshots_never_change_afterwards()
    {
        var ship = TestData.StarterShip();
        var canvas = new PaintCanvas(PaintLayer.Empty, p => ship.IndexOf(p) >= 0);
        Assert.False(canvas.Set(10_000, 10_000, 0x112233)); // no part there
        var at = ship.Cells[0].Pos;
        Assert.True(canvas.Set(at.X * 16, at.Y * 16, 0x112233));
        var first = canvas.Snapshot();
        canvas.Set(at.X * 16 + 1, at.Y * 16, 0x445566);
        Assert.Equal(PaintLayer.None, first.At(at.X * 16 + 1, at.Y * 16)); // the snapshot kept its own pixels
        Assert.Equal(0x445566u, canvas.Get(at.X * 16 + 1, at.Y * 16));
        canvas.Set(at.X * 16, at.Y * 16, PaintLayer.None);
        canvas.Set(at.X * 16 + 1, at.Y * 16, PaintLayer.None);
        Assert.True(canvas.Snapshot().IsEmpty); // a cell with no paint left is dropped
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_yard_with_a_Paint_Bay_builds_ships_painted_and_charges_a_kg_of_metal_a_cell(bool bay)
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = bay ? WithPaintBay(sector, game.ShipyardId) : sector.GetCraft(game.ShipyardId);
        Assert.Equal(bay, SectorState.HasPaintBay(yard));
        var design = Painted();
        var metal = yard.Inventory["metal"];
        var ledger = sector.ComputeMassLedger().TotalKg;
        var parts = design.ComputeBillOfMaterials(Catalog).ToWholeKg()["metal"];
        var order = sector.OrderBuild(yard.Id, design, Catalog);
        Assert.True(order.Accepted);
        Assert.Equal(metal - parts - (bay ? 2 : 0), yard.Inventory["metal"]);
        for (var t = 0; t < 120 * FixedStepClock.TicksPerSecond && yard.BuildQueue.Count > 0; t++) sector.Step();
        var built = sector.Crafts.Single(c => c.Id != yard.Id && c.Id != game.PlayerCraftId);
        Assert.Equal(bay ? 2 : 0, built.Design.Paint.Cells.Count);
        Assert.Equal(ledger, sector.ComputeMassLedger().TotalKg); // the paint's metal comes back as slag: nothing appears or vanishes

        var json = SaveGameSerializer.ToJson(sector, game.PlayerCraftId);
        var loaded = SaveGameSerializer.FromJson(json, Catalog).Sector;
        Assert.True(loaded.GetCraft(built.Id).Design.Paint.SameAs(built.Design.Paint));
        Assert.Equal(json, SaveGameSerializer.ToJson(loaded, game.PlayerCraftId));
    }

    [Fact]
    public void Repainting_needs_a_dock_a_bay_and_metal_and_charges_only_changed_cells()
    {
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var ship = sector.GetCraft(game.PlayerCraftId);
        var scheme = ship.Design.WithPaint(Painted().Paint);
        Assert.Contains("Paint Bay", sector.PaintDocked(yard.Id, ship.Id, scheme).Message);
        WithPaintBay(sector, yard.Id);
        var undocked = sector.PaintDocked(yard.Id, ship.Id, scheme);
        Assert.False(undocked.Done, undocked.Message);
        Assert.Contains("ock", undocked.Message);
        ship.Position = sector.BerthPosition(yard, 0, ship.CollisionRadiusM, yard.Position);
        ship.Velocity = yard.Velocity;
        Assert.True(sector.TryDock(ship.Id).Done);
        var metal = yard.Inventory["metal"];
        var ledger = sector.ComputeMassLedger().TotalKg;
        Assert.True(sector.PaintDocked(yard.Id, ship.Id, scheme).Done);
        Assert.Equal(metal - 2, yard.Inventory["metal"]);
        Assert.Equal(ledger, sector.ComputeMassLedger().TotalKg);
        Assert.False(sector.PaintDocked(yard.Id, ship.Id, scheme).Done); // already so
        Assert.True(sector.PaintDocked(yard.Id, ship.Id, ship.Design.WithPaint(PaintLayer.Empty)).Done); // taking paint off is free
        Assert.Equal(metal - 2, yard.Inventory["metal"]);
        var other = new ShipDesign("x", "Other", ship.Design.Cells.Skip(1));
        Assert.Contains("don't match", sector.PaintDocked(yard.Id, ship.Id, other).Message);
    }

    [Fact]
    public void Refits_keep_the_paint_of_parts_that_stay()
    {
        var design = Painted();
        var red = design.Cells[0];
        var target = new ShipDesign(design.Id, design.Name, design.Cells.Select(c => c.Pos == design.Cells[1].Pos ? c with { PartId = "hull" } : c));
        var game = TestData.NewGame();
        var sector = game.Sector;
        var yard = sector.GetCraft(game.ShipyardId);
        var craft = new CraftState(sector.AllocateCraftId(), "Painted", design, design.ComputeStats(Catalog), sector.BerthPosition(yard, 1, 0, yard.Position), 0) { Velocity = yard.Velocity };
        sector.AddCraft(craft);
        craft.Position = sector.BerthPosition(yard, 1, craft.CollisionRadiusM, yard.Position);
        Assert.True(sector.TryDock(craft.Id).Done);
        yard.Inventory.Add(NewGame.StartingStockKg);
        if (design.Cells[1].PartId == "hull") return; // nothing to change in this layout
        Assert.True(sector.OrderRefit(yard.Id, craft.Id, target).Done);
        for (var t = 0; t < 20 * 60 * FixedStepClock.TicksPerSecond && craft.YardOrder is not null; t++) sector.Step();
        Assert.True(craft.Design.Paint.Painted(red.Pos)); // kept
        Assert.False(craft.Design.Paint.Painted(design.Cells[1].Pos)); // a new part: unpainted
    }

    [Fact]
    public void The_editor_takes_paint_as_one_undo_step_and_saves_it_with_the_design()
    {
        var editor = new BlueprintEditor(Catalog);
        editor.Load(TestData.StarterShip());
        var paint = Painted().Paint;
        Assert.True(editor.SetPaint(paint));
        Assert.True(editor.ToDesign().Paint.SameAs(paint));
        Assert.True(editor.Undo());
        Assert.True(editor.Paint.IsEmpty);
        Assert.True(editor.Redo());
        Assert.True(editor.Paint.SameAs(paint));
        var cell = editor.Cells.Keys.First(p => paint.Painted(p));
        Assert.True(editor.Remove(cell));
        Assert.False(editor.ToDesign().Paint.Painted(cell)); // paint goes with its part
    }
}
