#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ogs.Telemetry;
using Xunit;
using Schema = Ogs.Telemetry.Schema;

namespace OgsTsBridge.Tests
{
public class SessionFiniteTests
{
    readonly List<(FrameType type, byte[] datagram)> _sent = new();

    OgsSession NewSession()
    {
        var session = new OgsSession((t, d) => _sent.Add((t, d)), "finite-rig");
        session.DeclareObject("car", Schema.ObjectType.Vehicle);
        return session;
    }

    float? Number(OgsChannel channel) => SentFrames.TickValues(SentFrames.Tick(_sent))
        .Where(v => v.Id == channel.Id).Select(v => (float?)v.Number).SingleOrDefault();

    [Theory]
    [InlineData(false, double.NaN)]
    [InlineData(false, double.PositiveInfinity)]
    [InlineData(false, 1e300)]
    [InlineData(true, double.NaN)]
    [InlineData(true, double.NegativeInfinity)]
    public void A_Channel_Without_A_Finite_Value_Is_Left_Out_And_A_Force_Sends_Zero(bool changedOnly, double bad)
    {
        var session = NewSession();
        if (changedOnly) session.SendChangedChannelsOnly();
        var rpm = session.AddChannel("engine.rpm", "rpm");
        var torque = session.AddChannel("ffb.steering.torque", "Nm");
        session.Start(0.0);
        session.SetChannel(rpm, 900);
        session.SetChannel(torque, 2);
        session.Tick(0.1);

        session.SetChannel(rpm, bad);
        session.SetChannel(torque, bad);
        for (double t = 0.2; t < 3.0; t += 0.1)
        {
            session.Tick(t);
            Assert.Null(Number(rpm));
            Assert.Equal(0f, Number(torque));
        }

        session.SetChannel(rpm, 950);
        session.Tick(3.1);
        Assert.Equal(950f, Number(rpm));
    }

    [Fact]
    public void A_Non_Finite_Pose_Holds_The_Last_Finite_One_And_Drops_Dynamics()
    {
        var session = NewSession();
        session.Start(0.0);
        var orientation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f);
        session.SetPose(new Vector3(1, 2, 3), orientation);
        session.SetBodyDynamics(Vector3.UnitY, Vector3.Zero);
        session.Tick(0.1);

        session.SetPose(new Vector3(float.NaN, 0, 0), new Quaternion(float.PositiveInfinity, 0, 0, 1));
        session.SetBodyDynamics(new Vector3(float.NaN, 0, 0), Vector3.Zero);
        session.Tick(0.2);

        var obj = SentFrames.Part0(_sent).Objects[0];
        Assert.Equal((1f, 2f, 3f), (obj.Position.X, obj.Position.Y, obj.Position.Z));
        Assert.Equal((orientation.Y, orientation.W), (obj.Orientation.Y, obj.Orientation.W));
        Assert.Equal(CapnpGen.MotionObject.WHICH.NoDynamics, obj.which);

        session.SetKinematics(Vector3.UnitZ, new Vector3(0, float.PositiveInfinity, 0));
        session.Tick(0.3);
        Assert.Equal(CapnpGen.MotionObject.WHICH.NoDynamics, SentFrames.Part0(_sent).Objects[0].which);
    }

    [Fact]
    public void Non_Finite_Drive_Point_Values_Are_Not_Measured()
    {
        var session = NewSession();
        int wheel = session.AddWheel("FL", Vector3.Zero, float.NaN, driven: false, steered: true);
        int propeller = session.AddPropeller("prop", new Vector3(float.NaN, 0, 0), float.PositiveInfinity);
        int jet = session.AddJet("jet", Vector3.Zero);
        session.Start(0.0);

        session.SetWheel(wheel, float.PositiveInfinity, 0.5f, Schema.ContactMedium.Asphalt);
        session.SetWheelLoads(wheel, float.NegativeInfinity, 100f);
        session.SetWheelTyre(wheel, float.NaN, 80f, 1f);
        session.SetPropeller(propeller, float.NaN);
        session.SetJet(jet, float.PositiveInfinity);
        session.Tick(0.1);

        var points = SentFrames.Part0(_sent).Objects[0].DrivePoints;
        var state = Assert.Single(points).Wheel;
        Assert.Equal(CapnpGen.WheelState.slip.WHICH.NoSlip, state.Slip.which);
        Assert.Equal(0.5f, state.Compression.Value);
        Assert.Equal(CapnpGen.WheelState.torque.WHICH.NoTorque, state.Torque.which);
        Assert.Equal(100f, state.BrakePressure.Value);
        Assert.Equal(CapnpGen.WheelState.WHICH.NoTyre, state.which);
        var declared = SentFrames.Page0(_sent).Objects[0].DrivePoints;
        Assert.Equal(0f, declared[0].Wheel.Radius);
        Assert.Equal(0f, declared[1].Offset.X);
        Assert.Equal(0f, declared[1].Propeller.Diameter);
    }

    [Fact]
    public void Non_Finite_Environment_Gravity_And_Ranges_Never_Reach_Discovery()
    {
        var session = NewSession();
        session.DeclareGravity(float.NaN);
        session.AddChannel("engine.rpm", "rpm", min: 0, max: double.PositiveInfinity);
        session.SetEnvironment(float.NaN, 20f, 101325f);
        session.Start(0.0);

        var discovery = SentFrames.Page0(_sent);
        Assert.Equal(9.81f, discovery.Environment.Gravity);
        Assert.Equal(CapnpGen.Environment.atmosphere.WHICH.NoAtmosphere, discovery.Environment.Atmosphere.which);
        Assert.Equal(0, discovery.Objects[0].Channels[0].Range.Max);
    }
}
}
