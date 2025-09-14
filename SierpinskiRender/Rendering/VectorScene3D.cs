using System;
using System.Collections.Generic;
using System.Threading;

namespace SierpinskiRender.Rendering
{
    public class VectorScene3D
    {
        private readonly List<Vector3> _points = new List<Vector3>(1024);
        private readonly object _lock = new object();
        private int _version;

        public int Version => Volatile.Read(ref _version);

        public void Clear()
        {
            lock (_lock)
            {
                _points.Clear();
                Interlocked.Increment(ref _version);
            }
        }

        public void AddPoint(Vector3 p)
        {
            lock (_lock)
            {
                _points.Add(p);
            }
        }

        public void AddPoints(IEnumerable<Vector3> pts)
        {
            lock (_lock)
            {
                _points.AddRange(pts);
            }
        }

        public Vector3[] Snapshot()
        {
            lock (_lock)
            {
                var arr = new Vector3[_points.Count];
                _points.CopyTo(arr);
                return arr;
            }
        }

        public int Count
        {
            get { lock (_lock) return _points.Count; }
        }

        public void Commit()
        {
            // Increments the version to indicate scene content changed.
            Interlocked.Increment(ref _version);
        }
    }
}
