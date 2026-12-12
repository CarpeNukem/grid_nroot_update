using System;
using System.Numerics;
using Xunit;

namespace GridNrootUpdate.Tests;

/// <summary>The club's moving lift doors: whom they open for, how they move, and that the leaves always fit the walls.</summary>
public sealed class LiftDoorwayTests
{
    public static TheoryData<string> Doors => ["up", "down"];

    private static LiftDoorway Door(string id) => id == "up" ? LiftDoorway.Up() : LiftDoorway.Down();

    private static Vector3 At(LiftDoorway door, float before, float over = 0f)
        => new(door.X + before, door.Floor + over, (door.Z0 + door.Z1) / 2);

    private static void Pass(LiftDoorway door, float seconds, params Vector3[] people)
    {
        for (var t = 0f; t < seconds - 0.001f; t += 0.02f)
        {
            door.Look(people);
            door.Step(0.02f);
        }
    }

    [Theory, MemberData(nameof(Doors))]
    public void Opens_for_someone_walking_up_and_shuts_after_they_have_gone(string id)
    {
        var door = Door(id);
        Pass(door, 2f);
        Assert.Equal(0f, door.Progress);

        Pass(door, LiftDoorway.OpenSeconds + 0.1f, At(door, 2.5f));
        Assert.Equal(1f, door.Progress);

        // Still there: it stays open however long they stand.
        Pass(door, 30f, At(door, 2.5f));
        Assert.Equal(1f, door.Progress);

        // Gone: open a moment longer, then shut.
        Pass(door, LiftDoorway.StayOpen - 0.1f);
        Assert.Equal(1f, door.Progress);
        Pass(door, 0.1f + LiftDoorway.CloseSeconds + 0.1f);
        Assert.Equal(0f, door.Progress);
    }

    [Theory, MemberData(nameof(Doors))]
    public void Opens_from_inside_the_lift_too_and_for_anyone_of_many(string id)
    {
        var door = Door(id);
        Assert.True(door.Opens(At(door, -1f)));
        Pass(door, 1f, new Vector3(10, 0, 10), new Vector3(-5, 22.9f, 3), At(door, -1f));
        Assert.Equal(1f, door.Progress);
    }

    [Theory, MemberData(nameof(Doors))]
    public void Stays_shut_for_people_further_off_at_the_other_lift_or_on_another_floor(string id)
    {
        var door = Door(id);
        Assert.False(door.Opens(At(door, LiftDoorway.Front + 0.2f)));
        Assert.False(door.Opens(At(door, 1f, over: 5f)));
        // On the way down the shaft.
        Assert.False(door.Opens(At(door, -1f, over: -3f)));
        // Walking straight out of the arrival beside it: the ground floor's is at z -0.42..1.84, the club's at -3.19..-0.78.
        var arrival = id == "up" ? 0.71f : -1.985f;
        Assert.False(door.Opens(new Vector3(door.X + 1f, door.Floor, arrival)));
    }

    [Fact]
    public void Someone_at_one_lift_never_opens_the_other()
    {
        LiftDoorway up = LiftDoorway.Up(), down = LiftDoorway.Down();
        Assert.False(up.Opens(At(down, 1f)));
        Assert.False(down.Opens(At(up, 1f)));
    }

    [Theory, MemberData(nameof(Doors))]
    public void Someone_coming_back_turns_a_closing_door_round_where_it_is(string id)
    {
        var door = Door(id);
        Pass(door, 1f, At(door, 1f));
        Pass(door, LiftDoorway.StayOpen + (LiftDoorway.CloseSeconds / 2));
        var half = door.Progress;
        Assert.InRange(half, 0.3f, 0.7f);
        Pass(door, 0.02f, At(door, 1f));
        Assert.InRange(door.Progress, half, half + 0.05f);
    }

    [Theory, MemberData(nameof(Doors))]
    public void The_leaves_meet_when_shut_cover_the_opening_and_stay_in_their_walls(string id)
    {
        var door = Door(id);
        var (a, b) = door.Reach();
        Assert.Equal(door.Half, b, 4);
        Assert.True(a - door.Width < 0f, "light shows at the jamb");

        for (var step = 0; step <= 60; step++)
        {
            (a, b) = door.Reach();
            // The sections overlap all the way, b leads, and neither reaches through the wall into the bay beside it.
            Assert.True(a - (b - door.Width) >= 0.02f, $"a gap between the sections at {door.Progress:0.00}");
            Assert.True(b >= a - 0.01f || door.Progress > 0.9f);
            Assert.True(a - door.Width > -LiftDoorway.WallDeep + 0.02f);
            Assert.True(b - door.Width > -LiftDoorway.WallDeep + 0.02f);
            door.Look([At(door, 1f)]);
            door.Step(LiftDoorway.OpenSeconds / 60f);
        }

        // Open: both parked over the venue pack's own 0.34 m leaf, the front one covering it.
        Assert.Equal(1f, door.Progress, 3);
        Assert.True(a > 0.34f && b < a);
    }

    [Fact]
    public void The_shut_doors_stand_beside_the_moving_ones_and_never_in_them()
    {
        foreach (var (shut, moving) in new[] { (ShutDoorway.Ground, LiftDoorway.Up()), (ShutDoorway.Club, LiftDoorway.Down()) })
        {
            Assert.Equal(moving.X, shut.X);
            Assert.Equal(moving.Foot, shut.Foot);
            // The wall between the two bays is there, half a metre of it.
            var wall = MathF.Max(shut.Z0 - moving.Z1, moving.Z0 - shut.Z1);
            Assert.InRange(wall, 0.45f, 0.55f);
        }
        // Half of each opening, as tools/PropBuilder/LiftDoorModel.cs has it (GroundHalf, ClubHalf).
        Assert.Equal(1.085f, ShutDoorway.Ground.Half, 3);
        Assert.Equal(1.251f, ShutDoorway.Club.Half, 3);
    }

    [Theory, MemberData(nameof(Doors))]
    public void A_shut_call_forgets_who_was_there(string id)
    {
        var door = Door(id);
        Pass(door, 1f, At(door, 1f));
        door.Shut();
        door.Step(0.02f);
        Assert.Equal(0f, door.Progress);
    }
}
