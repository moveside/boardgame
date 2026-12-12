using System;
using System.Collections.Generic;
using Boardgame.Protocol;
using UnityEngine;

namespace Boardgame.Games.PointOmok
{
    /// <summary>
    /// 이번 턴에 놓을 칸 3개를 고르는 규칙 (docs/games/point-omok.md 2장, 5장).
    /// 세 칸은 가로, 세로, 대각선 중 한 방향으로 붙어 있는 빈칸이어야 한다. 서버도 같은 규칙으로 다시 판정한다.
    /// 칸은 왼쪽 위가 (0, 0)이고 x는 오른쪽, y는 아래쪽으로 커진다.
    /// </summary>
    public sealed class CellPicker
    {
        public const int BoardSize = 19;
        public const int PickCount = 3;

        // 가로, 세로, 두 대각선. 반대 방향은 같은 줄이므로 넣지 않는다.
        private static readonly Vector2Int[] Directions =
        {
            new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(1, 1), new Vector2Int(1, -1),
        };

        private readonly PointOmokStone[,] stones; // [x, y]
        private readonly List<Vector2Int> picked = new List<Vector2Int>();

        /// <param name="stones">판에 놓인 돌 [x, y]. 부르는 쪽이 돌을 놓으면 바로 반영된다.</param>
        public CellPicker(PointOmokStone[,] stones)
        {
            this.stones = stones;
        }

        /// <summary>지금 고른 칸. 고른 순서.</summary>
        public IReadOnlyList<Vector2Int> Picked => picked;

        /// <summary>세 칸을 모두 골라 제출할 수 있는지.</summary>
        public bool IsComplete => picked.Count == PickCount;

        public void Clear()
        {
            picked.Clear();
        }

        /// <summary>칸을 눌렀을 때. 고른 칸이면 해제하고, 고를 수 있는 칸이면 고른다. 바뀐 것이 없으면 false.</summary>
        public bool Toggle(Vector2Int cell)
        {
            if (picked.Remove(cell))
            {
                return true;
            }
            bool canPick = picked.Count == 0 ? HasLine(cell) : Candidates().Contains(cell);
            if (!canPick)
            {
                return false;
            }
            picked.Add(cell);
            return true;
        }

        /// <summary>
        /// 고른 칸에 이어서 고를 수 있는 칸. 이 중 무엇을 골라도 세 칸을 완성할 수 있다.
        /// 하나도 고르지 않았거나 세 칸을 모두 골랐으면 비어 있다.
        /// </summary>
        public List<Vector2Int> Candidates()
        {
            var result = new List<Vector2Int>();
            if (picked.Count == 0 || IsComplete)
            {
                return result;
            }
            foreach (Vector2Int[] line in LinesThrough(picked[0]))
            {
                if (!picked.TrueForAll(cell => Array.IndexOf(line, cell) >= 0))
                {
                    continue;
                }
                foreach (Vector2Int cell in line)
                {
                    // 한 칸만 골랐을 때는 바로 옆 칸만 보여 준다. 두 칸 떨어진 칸까지 보여 주면 너무 많다.
                    bool near = picked.Count > 1 || IsAdjacent(cell, picked[0]);
                    if (near && !picked.Contains(cell) && !result.Contains(cell))
                    {
                        result.Add(cell);
                    }
                }
            }
            return result;
        }

        /// <summary>이 칸을 넣어 빈칸 3개를 이을 수 있는지.</summary>
        private bool HasLine(Vector2Int cell)
        {
            foreach (Vector2Int[] _ in LinesThrough(cell))
            {
                return true;
            }
            return false;
        }

        // cell을 지나고 세 칸이 모두 빈칸인 줄
        private IEnumerable<Vector2Int[]> LinesThrough(Vector2Int cell)
        {
            foreach (Vector2Int direction in Directions)
            {
                for (int offset = 0; offset < PickCount; offset++)
                {
                    Vector2Int first = cell - direction * offset;
                    var line = new[] { first, first + direction, first + direction * 2 };
                    if (Array.TrueForAll(line, IsEmpty))
                    {
                        yield return line;
                    }
                }
            }
        }

        private bool IsEmpty(Vector2Int cell)
        {
            return cell.x >= 0 && cell.x < BoardSize && cell.y >= 0 && cell.y < BoardSize
                && stones[cell.x, cell.y] == PointOmokStone.None;
        }

        private static bool IsAdjacent(Vector2Int a, Vector2Int b)
        {
            return Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y)) == 1;
        }
    }
}
