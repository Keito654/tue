using Tue.App;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Tests.App;

[TestClass]
public class LineJointsTests
{
    static string Draw(LineJoints joints, LineGlyphs lines)
    {
        var cells = joints.In(lines).ToDictionary(cell => (cell.X, cell.Y), cell => cell.Glyph.ToString());
        return string.Join('\n', Enumerable.Range(0, cells.Keys.Max(cell => cell.Y) + 1).Select(y =>
            string.Concat(Enumerable.Range(0, cells.Keys.Max(cell => cell.X) + 1).Select(x => cells.GetValueOrDefault((x, y), " "))).TrimEnd()));
    }

    static LineJoints Frame()
    {
        var joints = new LineJoints();
        joints.AddBox(new Rectangle(0, 0, 13, 7));
        joints.AddVertical(4, 0, 7);
        joints.AddHorizontal(4, 4, 9);
        joints.AddVertical(8, 0, 7);
        joints.AddHorizontal(0, 2, 5);
        return joints;
    }

    [TestMethod]
    public void Lines_that_meet_are_joined() => Assert.AreEqual("""
        ╭───┬───┬───╮
        │   │   │   │
        ├───┤   │   │
        │   │   │   │
        │   ├───┼───┤
        │   │   │   │
        ╰───┴───┴───╯
        """.ReplaceLineEndings("\n"), Draw(Frame(), LineGlyphs.Rounded));

    [TestMethod]
    public void The_glyphs_come_from_the_given_set() => Assert.AreEqual("""
        ╔═══╦═══╦═══╗
        ║   ║   ║   ║
        ╠═══╣   ║   ║
        ║   ║   ║   ║
        ║   ╠═══╬═══╣
        ║   ║   ║   ║
        ╚═══╩═══╩═══╝
        """.ReplaceLineEndings("\n"), Draw(Frame(), LineGlyphs.Double));

    [TestMethod]
    public void Boxes_that_share_an_edge_become_one_frame()
    {
        var joints = new LineJoints();
        joints.AddBox(new Rectangle(0, 0, 4, 3));
        joints.AddBox(new Rectangle(3, 0, 4, 3));
        joints.AddBox(new Rectangle(0, 2, 7, 3));
        Assert.AreEqual("""
            ┌──┬──┐
            │  │  │
            ├──┴──┤
            │     │
            └─────┘
            """.ReplaceLineEndings("\n"), Draw(joints, LineGlyphs.Single));
    }

    [TestMethod]
    public void Loose_ends_and_single_cells_stay_straight()
    {
        var joints = new LineJoints();
        joints.AddHorizontal(0, 0, 3);
        joints.AddVertical(4, 0, 2);
        joints.AddHorizontal(0, 1, 1);
        joints.AddVertical(2, 1, 1);
        joints.AddHorizontal(0, 2, 0);
        Assert.AreEqual("─── │\n─ │ │", Draw(joints, LineGlyphs.Single));
    }
}
