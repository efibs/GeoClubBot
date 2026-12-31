using UseCases.OutputPorts.AI;

namespace UseCases.UseCases.AI.StreetView;

/// <summary>
/// Which views of a panorama show what the player saw. Pure.
///
/// A round the player could look around in is shown as four views a quarter-turn apart, starting where
/// the round started; one they could not rotate is shown as the single view they had, at its heading,
/// pitch and zoom. Four is what the free thumbnail endpoint and a free vision model handle well: the
/// endpoint serves at most 1024 pixels across, so fewer, wider views would show each clue smaller.
/// Close-ups can be added for what is still too small in them (<see cref="CloseUps"/>, #696).
/// </summary>
public static class StreetViewAngles
{
    /// <summary>Each view of a whole panorama covers a quarter of it.</summary>
    public const double QuarterFieldOfView = 90;

    /// <summary>
    /// GeoGuessr's horizontal field of view at zoom 0, as GeoNN measured it against the game: each zoom
    /// level halves the tangent of half the angle.
    /// </summary>
    public const double FieldOfViewAtZoomZero = 126.87;

    /// <summary>Width over height of every view read: 1024 x 576.</summary>
    public const double AspectRatio = 16d / 9;

    /// <summary>The widest a fixed close-up is: a third of a quarter-turn, so what it shows is three times as large.</summary>
    public const double CloseUpFieldOfView = 30;

    /// <summary>The narrowest view worth asking for: below it the panorama has no more detail to give.</summary>
    public const double NarrowestFieldOfView = 10;

    /// <summary>
    /// Where the fixed close-ups look, as degrees from the round's start heading and above the horizon:
    /// down the road, then its left and right edge. A round starts looking along the road (ten of ten
    /// rounds of two games were within 10 degrees of the car's axis, 2026-12-25).
    /// </summary>
    private static readonly (double Turn, double Pitch)[] CloseUpDirections = [(0, -3), (-25, -8), (25, -8)];

    /// <summary>The views of a round, as the game showed it.</summary>
    public static IReadOnlyList<StreetViewAngle> ForRound(PanoramaViewMode mode, double? heading, double? pitch, double? zoom)
    {
        var start = Normalise(heading ?? 0);
        return mode == PanoramaViewMode.FixedView
            ? [new StreetViewAngle(start, Math.Clamp(pitch ?? 0, -90, 90), FieldOfView(zoom))]
            : Around(start);
    }

    /// <summary>
    /// The views of a place a Maps link names: where the link looks first, as it shows it, then the rest
    /// of the panorama, since whoever sent it could look around.
    /// </summary>
    public static IReadOnlyList<StreetViewAngle> ForSpot(StreetViewSpot spot)
    {
        ArgumentNullException.ThrowIfNull(spot);

        var around = Around(Normalise(spot.Heading ?? 0));
        if (spot.Pitch is null && spot.FieldOfView is null)
        {
            return around;
        }

        return
        [
            around[0] with
            {
                Pitch = Math.Clamp(spot.Pitch ?? 0, -90, 90),
                FieldOfView = Math.Clamp(spot.FieldOfView ?? QuarterFieldOfView, 30, FieldOfViewAtZoomZero)
            },
            .. around.Skip(1)
        ];
    }

    /// <summary>
    /// Close-ups to read besides a place's views: down the road and along its edges when
    /// <paramref name="ofTheRoad"/>, then the <paramref name="areas"/> named by GeoNN. Beside a single view,
    /// the only one the player had, each is moved to lie wholly inside it, and left out when its centre is
    /// outside or the view is too narrow already, so no clue is found that the player could not see.
    /// </summary>
    /// <param name="views">The place's views (<see cref="ForRound"/>, <see cref="ForSpot"/>).</param>
    public static IReadOnlyList<StreetViewAngle> CloseUps(
        IReadOnlyList<StreetViewAngle> views,
        bool ofTheRoad,
        IReadOnlyList<StreetViewAngle> areas)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(areas);
        if (views.Count == 0)
        {
            return [];
        }

        var start = views[0];
        var only = views.Count == 1 ? start : null;
        var closeUps = new List<StreetViewAngle>();
        if (ofTheRoad)
        {
            var fieldOfView = only is null ? CloseUpFieldOfView : Math.Min(CloseUpFieldOfView, only.FieldOfView / 3);
            closeUps.AddRange(CloseUpDirections.Select(direction => new StreetViewAngle(
                Normalise(start.Heading + (direction.Turn * fieldOfView / CloseUpFieldOfView)), direction.Pitch, fieldOfView)));
        }

        closeUps.AddRange(areas);
        return
        [
            .. closeUps
                .Where(closeUp => closeUp.FieldOfView >= NarrowestFieldOfView)
                .Select(closeUp => only is null ? closeUp : MoveInside(closeUp, only))
                .OfType<StreetViewAngle>()
                .Select(closeUp => closeUp with { Heading = Normalise(closeUp.Heading), IsCloseUp = true })
        ];
    }

    /// <summary>
    /// The close-up moved towards the view's centre just far enough to show nothing outside the view; null
    /// when its centre is outside the view, or it is no close-up of it (more than half as wide).
    /// </summary>
    private static StreetViewAngle? MoveInside(StreetViewAngle closeUp, StreetViewAngle view)
    {
        if (closeUp.FieldOfView > view.FieldOfView / 2)
        {
            return null;
        }

        var camera = new Camera(view);
        if (camera.Project(new Camera(closeUp).Forward) is not { } centre || !camera.Shows(centre))
        {
            return null;
        }

        const int steps = 50;
        for (var step = steps; step >= 0; step--)
        {
            var share = (double)step / steps;
            var moved = step == steps ? closeUp : camera.Towards(centre.X * share, centre.Y * share, closeUp.FieldOfView);
            if (new Camera(moved).Corners().All(corner => camera.Project(corner) is { } point && camera.Shows(point)))
            {
                return moved;
            }
        }

        return null;
    }

    /// <summary>GeoGuessr's field of view at a zoom level, in degrees.</summary>
    public static double FieldOfView(double? zoom)
    {
        var halfTangent = Math.Tan(FieldOfViewAtZoomZero * Math.PI / 360) / Math.Pow(2, Math.Max(0, zoom ?? 0));
        return Math.Clamp(Math.Atan(halfTangent) * 360 / Math.PI, 10, FieldOfViewAtZoomZero);
    }

    private static StreetViewAngle[] Around(double start) =>
        [.. Enumerable.Range(0, 4).Select(quarter => new StreetViewAngle(Normalise(start + (quarter * 90)), 0, QuarterFieldOfView))];

    private static double Normalise(double heading) => heading is >= 0 and < 360 ? heading : ((heading % 360) + 360) % 360;

    /// <summary>A view as a flat picture: where a direction lies in it, as tangents right of and above its centre.</summary>
    private sealed class Camera
    {
        private readonly (double X, double Y, double Z) _right;
        private readonly (double X, double Y, double Z) _up;
        private readonly double _halfWidth;
        private readonly double _halfHeight;

        public Camera(StreetViewAngle view)
        {
            var heading = view.Heading * Math.PI / 180;
            var pitch = view.Pitch * Math.PI / 180;

            // East, north, up.
            Forward = (Math.Sin(heading) * Math.Cos(pitch), Math.Cos(heading) * Math.Cos(pitch), Math.Sin(pitch));
            _right = (Math.Cos(heading), -Math.Sin(heading), 0);
            _up = (-Math.Sin(heading) * Math.Sin(pitch), -Math.Cos(heading) * Math.Sin(pitch), Math.Cos(pitch));
            _halfWidth = Math.Tan(view.FieldOfView * Math.PI / 360);
            _halfHeight = _halfWidth / AspectRatio;
        }

        public (double X, double Y, double Z) Forward { get; }

        public IEnumerable<(double X, double Y, double Z)> Corners() =>
            [Direction(-_halfWidth, -_halfHeight), Direction(-_halfWidth, _halfHeight), Direction(_halfWidth, -_halfHeight), Direction(_halfWidth, _halfHeight)];

        /// <summary>Null for a direction behind the camera.</summary>
        public (double X, double Y)? Project((double X, double Y, double Z) direction)
        {
            var depth = Dot(direction, Forward);
            return depth <= 0 ? null : (Dot(direction, _right) / depth, Dot(direction, _up) / depth);
        }

        public bool Shows((double X, double Y) point) =>
            Math.Abs(point.X) <= _halfWidth + 1e-9 && Math.Abs(point.Y) <= _halfHeight + 1e-9;

        /// <summary>A view of the given width that looks at a point of this one.</summary>
        public StreetViewAngle Towards(double x, double y, double fieldOfView)
        {
            var direction = Direction(x, y);
            return new StreetViewAngle(
                Normalise(Math.Atan2(direction.X, direction.Y) * 180 / Math.PI),
                Math.Asin(direction.Z / Math.Sqrt(Dot(direction, direction))) * 180 / Math.PI,
                fieldOfView);
        }

        private (double X, double Y, double Z) Direction(double x, double y) =>
            (Forward.X + (x * _right.X) + (y * _up.X), Forward.Y + (x * _right.Y) + (y * _up.Y), Forward.Z + (x * _right.Z) + (y * _up.Z));

        private static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
            (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
    }
}
