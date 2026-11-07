#if TOOLS
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Misscore.Editor;

/// <summary>A wire drawn dashed: from an output port of one box to an input port of another, by box name and port index.</summary>
public readonly record struct DashedWire(string From, int FromPort, string To, int ToPort);

/// <summary>
/// Draws wires that are no connections of the <see cref="GraphEdit"/>: dashed, so they read as
/// something other than the way a graph runs — a condition handed to a row, say. It lies right
/// above the plain wires, like <see cref="LiveWireOverlay"/>, and follows the boxes as they move.
/// </summary>
[Tool]
public partial class DashedWireOverlay : Control {
    // Godot arrays, one entry per wire across the four, so an assembly reload keeps them.
    string[] _from = [];
    int[] _fromPort = [];
    string[] _to = [];
    int[] _toPort = [];

    /// <summary>The colour of the wires; their ports are usually this colour too.</summary>
    public Color WireColor { get; set; } = new("#e3b341");

    int Count => Mathf.Min(Mathf.Min(_from.Length, _fromPort.Length), Mathf.Min(_to.Length, _toPort.Length));

    public IReadOnlyList<DashedWire> Wires => [.. Enumerable.Range(0, Count).Select(i => new DashedWire(_from[i], _fromPort[i], _to[i], _toPort[i]))];

    public override void _Ready() {
        Name = "DashedWires";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        SetProcess(false);
    }

    public void ShowWires(IEnumerable<DashedWire> wires) {
        var list = wires.ToList();
        _from = [.. list.Select(w => w.From)];
        _fromPort = [.. list.Select(w => w.FromPort)];
        _to = [.. list.Select(w => w.To)];
        _toPort = [.. list.Select(w => w.ToPort)];
        // Boxes move and the view scrolls without telling the overlay, so it looks every frame while it has anything to draw.
        SetProcess(Count > 0);
        QueueRedraw();
    }

    public override void _Process(double delta) {
        if (IsVisibleInTree()) QueueRedraw();
    }

    /// <summary>The line of a wire in the overlay's coordinates, or null when one of its ends is gone.</summary>
    public Vector2[] LineOf(DashedWire wire) {
        if (GetParent() is not GraphEdit graph) return null;
        var from = graph.GetNodeOrNull<GraphNode>(wire.From);
        var to = graph.GetNodeOrNull<GraphNode>(wire.To);
        if (from == null || to == null || wire.FromPort >= from.GetOutputPortCount() || wire.ToPort >= to.GetInputPortCount()) return null;

        var zoom = graph.Zoom;
        return graph.GetConnectionLine(from.Position + from.GetOutputPortPosition(wire.FromPort) * zoom,
            to.Position + to.GetInputPortPosition(wire.ToPort) * zoom);
    }

    /// <summary>The wire that passes within <paramref name="reach"/> of a point in the overlay, if any.</summary>
    public DashedWire? WireAt(Vector2 point, float reach) {
        foreach (var wire in Wires) {
            var line = LineOf(wire);
            if (line == null) continue;
            for (var i = 1; i < line.Length; i++) {
                if (Geometry2D.GetClosestPointToSegment(point, line[i - 1], line[i]).DistanceTo(point) <= reach) return wire;
            }
        }
        return null;
    }

    public override void _Draw() {
        if (GetParent() is not GraphEdit graph) return;
        var zoom = graph.Zoom;
        var width = Mathf.Max(1f, graph.ConnectionLinesThickness * zoom * 0.75f);
        var color = new Color(WireColor, 0.8f);

        foreach (var wire in Wires) {
            var line = LineOf(wire);
            if (line == null) continue;
            for (var i = 1; i < line.Length; i++) DrawDashedLine(line[i - 1], line[i], color, width, 6f * zoom, antialiased: true);
        }
    }
}
#endif
