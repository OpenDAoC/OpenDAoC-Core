using System;
using System.Threading;
using DOL.Database;
using DOL.GS.Movement;

namespace DOL.GS
{
	public class Eques : GameNPC
	{
		public Eques() : base() { }

		private static int _spawnCount = 0;

		public override bool AddToWorld()
		{
			PathPoint start = BuildPatrolPath();
			X = start.X;
			Y = start.Y;
			Z = start.Z;
			SpawnPoint = new Point3D(start.X, start.Y, start.Z);

			if (!base.AddToWorld())
				return false;

			TetherRange = 0;
			CurrentPathPoint = start;
			return true;
		}

		private PathPoint BuildPatrolPath()
		{
			int[,] waypoints =
			{
				{ 32964, 41982, 15007 },
				{ 32083, 42010, 14767 },
				{ 32098, 37126, 14767 },
				{ 32974, 37123, 15007 },
				{ 33758, 37121, 15007 },
				{ 34641, 37118, 14767 },
				{ 34652, 41983, 14767 },
				{ 33748, 41983, 15007 }
			};

			int pointCount = waypoints.GetLength(0);
			int spawnIndex = Interlocked.Increment(ref _spawnCount);
			int slot = (spawnIndex - 1) % 3;

			double[] segmentLength = new double[pointCount];
			double totalLength = 0;

			for (int i = 0; i < pointCount; i++)
			{
				int next = (i + 1) % pointCount;
				double dx = waypoints[next, 0] - waypoints[i, 0];
				double dy = waypoints[next, 1] - waypoints[i, 1];
				segmentLength[i] = Math.Sqrt(dx * dx + dy * dy);
				totalLength += segmentLength[i];
			}

			double targetDistance = totalLength * slot / 3.0;
			double cumulative = 0;
			int segmentIndex = 0;
			double t = 0;

			for (int i = 0; i < pointCount; i++)
			{
				if (targetDistance <= cumulative + segmentLength[i] || i == pointCount - 1)
				{
					segmentIndex = i;
					t = segmentLength[i] > 0 ? (targetDistance - cumulative) / segmentLength[i] : 0;
					break;
				}

				cumulative += segmentLength[i];
			}

			if (t <= 0)
			{
				PathPoint plainFirst = null;
				PathPoint plainPrev = null;

				for (int i = 0; i < pointCount; i++)
				{
					int index = (segmentIndex + i) % pointCount;
					PathPoint point = new(waypoints[index, 0], waypoints[index, 1], waypoints[index, 2], (short) 100, EPathType.Loop, 0, "");
					plainFirst ??= point;
					point.Prev = plainPrev;

					if (plainPrev != null)
						plainPrev.Next = point;

					plainPrev = point;
				}

				return plainFirst;
			}

			int startNode = segmentIndex;
			int endNode = (segmentIndex + 1) % pointCount;

			int startX = (int) Math.Round(waypoints[startNode, 0] + t * (waypoints[endNode, 0] - waypoints[startNode, 0]));
			int startY = (int) Math.Round(waypoints[startNode, 1] + t * (waypoints[endNode, 1] - waypoints[startNode, 1]));
			int startZ = (int) Math.Round(waypoints[startNode, 2] + t * (waypoints[endNode, 2] - waypoints[startNode, 2]));

			PathPoint first = new(startX, startY, startZ, (short) 100, EPathType.Loop, 0, "");
			PathPoint prev = first;

			for (int i = 0; i < pointCount; i++)
			{
				int index = (endNode + i) % pointCount;
				PathPoint point = new(waypoints[index, 0], waypoints[index, 1], waypoints[index, 2], (short) 100, EPathType.Loop, 0, "");
				prev.Next = point;
				point.Prev = prev;
				prev = point;
			}

			return first;
		}
	}
}

namespace DOL.AI.Brain
{
	public class EquesBrain : StandardMobBrain
	{
	}
}
