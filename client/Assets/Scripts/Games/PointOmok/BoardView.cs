using System.Collections.Generic;
using Boardgame.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Games.PointOmok
{
    /// <summary>
    /// 포인트오목 판을 그린다. 선, 돌, 표시는 모두 코드로 만들므로 그림 파일이 없다.
    /// 판 배경 Image가 있는 정사각형 오브젝트에 붙인다. Pivot은 가운데(0.5, 0.5)여야 한다.
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        private const float LineWidth = 3f;
        private const float StoneSize = 0.92f;  // 칸 크기에 대한 돌의 크기. 고른 칸과 고를 수 있는 칸의 표시도 같다
        private const int SpriteSize = 128; // 돌 그림의 한 변 (픽셀). 2.5배로 확대해도 흐려지지 않는 크기

        private static readonly Color LineColor = new Color(0.25f, 0.18f, 0.10f, 1f);
        private static readonly Color PickedColor = new Color(0.12f, 0.35f, 0.92f, 1f);       // 고른 칸: 진한 파란색
        private static readonly Color CandidateColor = new Color(0.30f, 0.75f, 1.00f, 0.60f); // 이어서 고를 수 있는 칸: 투명한 하늘색
        private static readonly Color RecentColor = new Color(0.95f, 0.25f, 0.20f, 1f);       // 방금 놓인 돌의 테두리
        private static readonly Color FiveLineColor = new Color(1.00f, 0.35f, 0.10f, 0.75f);  // 오목이 된 줄

        /// <summary>포인트를 걸 칸 3개의 색. 거는 버튼과 짝을 알아볼 수 있게 서로 다르다.</summary>
        public static readonly IReadOnlyList<Color> BidColors = new[]
        {
            new Color(0.12f, 0.35f, 0.92f, 1f), // 파랑
            new Color(0.04f, 0.50f, 0.25f, 1f), // 초록
            new Color(0.62f, 0.15f, 0.70f, 1f), // 보라
        };

        [SerializeField] private TMP_FontAsset numberFont; // 칸에 건 포인트

        private readonly List<Image> candidateMarks = new List<Image>();
        private readonly List<Image> pickedMarks = new List<Image>();
        private readonly List<Image> recentMarks = new List<Image>();
        private readonly List<TMP_Text> bidTexts = new List<TMP_Text>(); // pickedMarks와 같은 차례
        private readonly List<Object> createdAssets = new List<Object>(); // 직접 만들어 직접 지워야 하는 텍스처와 스프라이트

        private bool built;
        private float boardWidth;
        private float cellSize;
        private RectTransform candidateLayer;
        private RectTransform pickedLayer;
        private RectTransform stoneLayer;
        private RectTransform recentLayer;
        private RectTransform fiveLineLayer;
        private Sprite blackSprite;
        private Sprite whiteSprite;
        private Sprite markSprite; // 돌과 같은 모양. 색을 입혀서 쓴다
        private Sprite ringSprite;

        private void Awake()
        {
            if (numberFont == null)
            {
                Debug.LogError("[PointOmok] BoardView의 Number Font를 연결해야 합니다.", this);
            }
            Build();
        }

        private void OnDestroy()
        {
            foreach (Object asset in createdAssets)
            {
                Destroy(asset);
            }
        }

        // ---- 위치 ----

        /// <summary>칸 가운데의 위치. 판 가운데가 (0, 0)이고 확대는 반영하지 않는다.</summary>
        public Vector2 CellCenter(Vector2Int cell)
        {
            Build();
            return new Vector2((cell.x + 0.5f) * cellSize - boardWidth / 2f, boardWidth / 2f - (cell.y + 0.5f) * cellSize);
        }

        /// <summary>판 위의 위치(판 가운데가 (0, 0))에 있는 칸. 판 밖이면 false.</summary>
        public bool TryGetCell(Vector2 localPoint, out Vector2Int cell)
        {
            Build();
            cell = new Vector2Int(
                Mathf.FloorToInt((localPoint.x + boardWidth / 2f) / cellSize),
                Mathf.FloorToInt((boardWidth / 2f - localPoint.y) / cellSize));
            return cell.x >= 0 && cell.x < CellPicker.BoardSize && cell.y >= 0 && cell.y < CellPicker.BoardSize;
        }

        // ---- 돌과 표시 ----

        /// <summary>돌 그림. 화면의 다른 곳에서 돌 색을 보여 줄 때도 쓴다.</summary>
        public Sprite StoneSprite(PointOmokStone stone)
        {
            Build();
            return stone == PointOmokStone.Black ? blackSprite : whiteSprite;
        }

        /// <summary>고른 칸 표시의 그림. 흰색이므로 색을 입혀서 쓴다.</summary>
        public Sprite MarkSprite
        {
            get
            {
                Build();
                return markSprite;
            }
        }

        /// <summary>돌을 놓는다. 한 번 놓은 돌은 없어지지 않는다.</summary>
        public void PlaceStone(Vector2Int cell, PointOmokStone stone)
        {
            Build();
            Image image = NewImage("Stone", stoneLayer, StoneSprite(stone), Color.white, Vector2.one * (cellSize * StoneSize));
            image.rectTransform.anchoredPosition = CellCenter(cell);
        }

        /// <summary>고른 칸을 표시한다. ShowBids로 표시한 것은 지운다.</summary>
        public void ShowPicked(IReadOnlyList<Vector2Int> cells)
        {
            Build();
            ShowMarks(pickedMarks, pickedLayer, markSprite, PickedColor, StoneSize, cells);
            foreach (TMP_Text text in bidTexts)
            {
                text.gameObject.SetActive(false);
            }
        }

        /// <summary>포인트를 걸 칸을 칸마다 다른 색(BidColors)으로 표시하고, 건 포인트를 적는다. points는 cells와 같은 차례.</summary>
        public void ShowBids(IReadOnlyList<Vector2Int> cells, IReadOnlyList<int> points)
        {
            ShowPicked(cells);
            for (int i = 0; i < cells.Count; i++)
            {
                if (i == bidTexts.Count)
                {
                    bidTexts.Add(NewNumber(pickedMarks[i].rectTransform));
                }
                pickedMarks[i].color = BidColors[i];
                bidTexts[i].text = points[i].ToString();
                bidTexts[i].fontSize = cellSize * (points[i] < 10 ? 0.65f : 0.55f); // 두 자리도 원 안에 들어가게
                bidTexts[i].gameObject.SetActive(true);
            }
        }

        /// <summary>이어서 고를 수 있는 칸을 표시한다.</summary>
        public void ShowCandidates(IReadOnlyList<Vector2Int> cells)
        {
            Build();
            ShowMarks(candidateMarks, candidateLayer, markSprite, CandidateColor, StoneSize, cells);
        }

        /// <summary>방금 놓인 돌에 테두리를 표시한다.</summary>
        public void ShowRecent(IReadOnlyList<Vector2Int> cells)
        {
            Build();
            ShowMarks(recentMarks, recentLayer, ringSprite, RecentColor, 1f, cells);
        }

        /// <summary>오목이 된 줄 하나를 강조한다. first와 last는 줄의 양 끝 칸.</summary>
        public void AddFiveLine(Vector2Int first, Vector2Int last)
        {
            Build();
            Vector2 from = CellCenter(first);
            Vector2 to = CellCenter(last);
            Vector2 delta = to - from;
            Image image = NewImage("FiveLine", fiveLineLayer, null, FiveLineColor, new Vector2(delta.magnitude, cellSize * 0.2f));
            image.rectTransform.anchoredPosition = (from + to) / 2f;
            image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }

        // ---- 만들기 ----

        // 다른 스크립트의 Awake나 OnEnable에서 먼저 쓸 수 있으므로 처음 쓸 때 만든다.
        private void Build()
        {
            if (built)
            {
                return;
            }
            built = true;

            var rect = (RectTransform)transform;
            boardWidth = rect.rect.width;
            cellSize = boardWidth / CellPicker.BoardSize;

            blackSprite = CreateDisc(new Color(0.10f, 0.10f, 0.10f), new Color(0f, 0f, 0f), 0.06f);
            whiteSprite = CreateDisc(new Color(0.97f, 0.97f, 0.97f), new Color(0.35f, 0.35f, 0.35f), 0.06f);
            markSprite = CreateDisc(Color.white, new Color(0.75f, 0.75f, 0.75f), 0.06f);
            ringSprite = CreateDisc(new Color(1f, 1f, 1f, 0f), Color.white, 0.16f);

            // 아래에 있는 것부터 만든다.
            BuildLines(NewLayer("Lines"));
            candidateLayer = NewLayer("Candidates");
            pickedLayer = NewLayer("Picked");
            stoneLayer = NewLayer("Stones");
            recentLayer = NewLayer("Recent");
            fiveLineLayer = NewLayer("FiveLines");
        }

        // 돌은 선이 만나는 곳에 놓이므로, 선은 칸의 가운데를 지난다.
        private void BuildLines(RectTransform layer)
        {
            const int last = CellPicker.BoardSize - 1;
            float length = cellSize * last + LineWidth;
            for (int i = 0; i <= last; i++)
            {
                Image horizontal = NewImage("Horizontal", layer, null, LineColor, new Vector2(length, LineWidth));
                horizontal.rectTransform.anchoredPosition = new Vector2(0f, CellCenter(new Vector2Int(0, i)).y);
                Image vertical = NewImage("Vertical", layer, null, LineColor, new Vector2(LineWidth, length));
                vertical.rectTransform.anchoredPosition = new Vector2(CellCenter(new Vector2Int(i, 0)).x, 0f);
            }
            for (int x = 3; x <= last; x += 6) // 위치를 알아보기 쉽게 하는 점 9개
            {
                for (int y = 3; y <= last; y += 6)
                {
                    Image dot = NewImage("Dot", layer, blackSprite, LineColor, Vector2.one * (cellSize * 0.24f));
                    dot.rectTransform.anchoredPosition = CellCenter(new Vector2Int(x, y));
                }
            }
        }

        private void ShowMarks(List<Image> marks, RectTransform layer, Sprite sprite, Color color, float sizeInCells,
            IReadOnlyList<Vector2Int> cells)
        {
            while (marks.Count < cells.Count)
            {
                marks.Add(NewImage("Mark", layer, sprite, color, Vector2.one * (cellSize * sizeInCells)));
            }
            for (int i = 0; i < marks.Count; i++)
            {
                bool used = i < cells.Count;
                marks[i].gameObject.SetActive(used);
                if (used)
                {
                    marks[i].color = color; // 고른 칸의 표시는 ShowBids에서 색을 바꾼다
                    marks[i].rectTransform.anchoredPosition = CellCenter(cells[i]);
                }
            }
        }

        private RectTransform NewLayer(string layerName)
        {
            var rect = (RectTransform)new GameObject(layerName, typeof(RectTransform)).transform;
            rect.SetParent(transform, false);
            rect.sizeDelta = Vector2.zero; // 가운데 점 하나. 자식은 이 점을 기준으로 놓는다
            return rect;
        }

        private static Image NewImage(string objectName, RectTransform parent, Sprite sprite, Color color, Vector2 size)
        {
            var image = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<Image>();
            image.rectTransform.SetParent(parent, false);
            image.rectTransform.sizeDelta = size;
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false; // 터치는 판 배경이 받는다
            return image;
        }

        private TMP_Text NewNumber(RectTransform parent)
        {
            var text = new GameObject("Number", typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<TextMeshProUGUI>();
            text.rectTransform.SetParent(parent, false);
            text.rectTransform.sizeDelta = Vector2.one * cellSize;
            if (numberFont != null)
            {
                text.font = numberFont;
            }
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        // 테두리가 있는 원. edgeRatio는 반지름에 대한 테두리 두께.
        private Sprite CreateDisc(Color fill, Color edge, float edgeRatio)
        {
            var texture = new Texture2D(SpriteSize, SpriteSize, TextureFormat.RGBA32, true)
            {
                name = "PointOmokDisc",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, // 원래 크기보다 작게 그려도 가장자리가 거칠지 않게
            };
            const float center = (SpriteSize - 1) / 2f;
            const float radius = SpriteSize / 2f - 1f;
            float innerRadius = radius * (1f - edgeRatio);
            var pixels = new Color[SpriteSize * SpriteSize];
            for (int y = 0; y < SpriteSize; y++)
            {
                for (int x = 0; x < SpriteSize; x++)
                {
                    float distance = new Vector2(x - center, y - center).magnitude;
                    Color color = Color.Lerp(fill, edge, Mathf.Clamp01(distance - innerRadius + 0.5f));
                    color.a *= Mathf.Clamp01(radius - distance + 0.5f);
                    pixels[y * SpriteSize + x] = color;
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(true, true);
            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, SpriteSize, SpriteSize), new Vector2(0.5f, 0.5f));
            createdAssets.Add(sprite);
            createdAssets.Add(texture);
            return sprite;
        }
    }
}
