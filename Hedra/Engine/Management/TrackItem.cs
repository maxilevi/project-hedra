using System;

namespace Hedra.Engine.Management
{
    public class TrackItem
    {
        public TrackItem(Func<object> Getter, Action<object> Setter, bool ReleaseFirst, bool IsAngle = false)
        {
            this.Getter = Getter;
            this.Setter = Setter;
            this.ReleaseFirst = ReleaseFirst;
            this.IsAngle = IsAngle;
        }

        public Func<object> Getter { get; set; }
        public Action<object> Setter { get; set; }
        public bool ReleaseFirst { get; set; }

        /// <summary>A float angle in radians that must be interpolated along the shortest arc.</summary>
        public bool IsAngle { get; set; }
    }
}