using System;
using System.Collections.Generic;
using System.Linq;
using Boardgame.Common;
using Boardgame.Network;
using Boardgame.Protocol;
using Boardgame.Room;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Boardgame.Games.PointOmok
{
    /// <summary>
    /// 포인트오목 게임 화면 (docs/games/point-omok.md, PROTOCOL.md "포인트오목 진행").
    /// 서버가 보내는 알림(Ntf)에 따라 단계를 바꾼다. 시간이 지나면 서버가 대신 처리하고 같은 알림을 보내므로
    /// 단계는 요청을 보낸 것과 상관없이 알림만 보고 바꾼다.
    /// 재대결은 씬을 다시 불러와 처음 상태에서 시작한다.
    /// </summary>
    public sealed class PointOmokScreen : MonoBehaviour
    {
        private const float ResponseTimeoutSeconds = 5f;
        // 제한 시간이 지나고도 이만큼 알림이 없으면 연결이 끊긴 것으로 본다. 서버가 더 기다리는 1초를 포함한다.
        private const float SilenceLimitSeconds = 8f;
        private const int WarningSeconds = 5; // 남은 시간을 빨간색으로 보여 주기 시작하는 때
        private const string DisconnectedMessage = "서버와 연결이 끊겼어요. 다시 입장해 주세요.";
        private const string TimedOutMessage = "서버 응답이 없어요. 잠시 후 다시 입장해 주세요.";
        private const string RoomClosedMessage = "방장이 나가서 방이 없어졌어요.";

        private static readonly Color WarningColor = new Color(1f, 0.45f, 0.40f);

        private enum Phase
        {
            Waiting,           // 다음 알림을 기다리는 중 (시작 직후, 턴 결과 직후)
            Selecting,         // 내가 칸을 고르는 중
            OpponentSelecting, // 상대가 칸을 고르는 중
            Bidding,           // 포인트를 거는 중
            Finished,          // 결과를 보는 중
        }

        [Header("위쪽")]
        [SerializeField] private Button leaveButton;
        [SerializeField] private TMP_Text turnText;
        [SerializeField] private TMP_Text timerText;
        [SerializeField] private Image myStoneImage;
        [SerializeField] private TMP_Text myInfoText;
        [SerializeField] private Image opponentStoneImage;
        [SerializeField] private TMP_Text opponentInfoText;

        [Header("판")]
        [SerializeField] private BoardView board;
        [SerializeField] private BoardZoom zoom;
        [SerializeField] private TMP_Text guideText; // 턴 결과, 오류

        [Header("아래쪽 (단계에 따라 하나만 보인다)")]
        [SerializeField] private GameObject selectPanel;
        [SerializeField] private TMP_Text selectText;
        [SerializeField] private Button selectSubmitButton;
        [SerializeField] private BidPanel bidPanel;
        [SerializeField] private TMP_Text waitText;
        [SerializeField] private ResultPanel resultPanel;

        [Header("창")]
        [SerializeField] private ConfirmPopup leavePopup;

        private readonly PointOmokStone[,] stones = new PointOmokStone[CellPicker.BoardSize, CellPicker.BoardSize];
        private CellPicker picker;
        private PointOmokStone myStone;
        private Phase phase = Phase.Waiting;
        private uint turn;
        private int myPoints;
        private IReadOnlyList<Vector2Int> openCells = Array.Empty<Vector2Int>(); // 포인트를 걸 칸. 판에서 왼쪽부터 (세로줄이면 위부터)
        private int[] serverOrder = Array.Empty<int>(); // openCells의 칸마다 서버가 보낸 순서에서 몇 번째인지
        private bool submitted;     // 이번 단계의 요청을 보냈는지. 서버가 거절하면 다시 보낼 수 있게 푼다
        private float phaseDeadline;
        private bool timeOver;      // 이번 단계의 제한 시간이 지났는지
        private int shownSeconds = -1;
        private Color timerColor;

        private float? selectResDeadline; // 응답을 기다리는 중이면 그 시한
        private float? bidResDeadline;
        private float? leaveResDeadline;
        private float silenceDeadline;    // 이때까지 알림이 없으면 연결을 끊는다
        private bool timedOut;            // 응답이 없어 직접 연결을 끊었는지 (끊김 문구를 고르는 데 쓴다)
        private bool roomClosed;          // 방장이 나가서 방이 없어졌는지. 결과를 본 뒤 로비로 간다

        // 지금 칸을 고르거나 포인트를 걸 수 있는지
        private bool CanAct => !submitted && !timeOver && leaveResDeadline == null;

        private void Awake()
        {
            if (leaveButton == null || turnText == null || timerText == null || myStoneImage == null || myInfoText == null
                || opponentStoneImage == null || opponentInfoText == null || board == null || zoom == null || guideText == null
                || selectPanel == null || selectText == null || selectSubmitButton == null || bidPanel == null
                || waitText == null || resultPanel == null || leavePopup == null)
            {
                Debug.LogError("[PointOmok] PointOmokScreen의 항목을 모두 연결해야 합니다.", this);
                enabled = false;
                return;
            }
            picker = new CellPicker(stones);
            timerColor = timerText.color;
            leavePopup.Close();
        }

        private void OnEnable()
        {
            leaveButton.onClick.AddListener(OnLeaveClicked);
            selectSubmitButton.onClick.AddListener(OnSelectSubmitClicked);
            zoom.Tapped += OnBoardTapped;
            bidPanel.Submitted += OnBidSubmitted;
            bidPanel.PointsChanged += OnBidPointsChanged;
            resultPanel.Confirmed += OnResultConfirmed;

            NetworkManager network = NetworkManager.Instance;
            if (network == null)
            {
                Debug.Log("[PointOmok] NetworkManager가 없어 Login 씬으로 이동합니다. (PointOmok 씬에서 바로 Play한 경우)");
                SceneFlow.GoToLogin(null);
                return;
            }
            if (!network.IsConnected)
            {
                SceneFlow.GoToLogin(DisconnectedMessage); // 게임으로 넘어오는 사이에 연결이 끊겼다
                return;
            }
            network.SetHandler<PointOmokStartNtf>(PacketId.PointOmokStartNtf, OnStartNtf);
            network.SetHandler<PointOmokTurnNtf>(PacketId.PointOmokTurnNtf, OnTurnNtf);
            network.SetHandler<PointOmokSelectRes>(PacketId.PointOmokSelectRes, OnSelectRes);
            network.SetHandler<PointOmokSelectNtf>(PacketId.PointOmokSelectNtf, OnSelectNtf);
            network.SetHandler<PointOmokBidRes>(PacketId.PointOmokBidRes, OnBidRes);
            network.SetHandler<PointOmokResultNtf>(PacketId.PointOmokResultNtf, OnResultNtf);
            network.SetHandler<PointOmokEndNtf>(PacketId.PointOmokEndNtf, OnEndNtf);
            network.SetHandler<RoomLeaveRes>(PacketId.RoomLeaveRes, OnRoomLeaveRes);
            network.SetHandler<RoomJoinNtf>(PacketId.RoomJoinNtf, OnRoomJoinNtf);
            network.SetHandler<RoomLeaveNtf>(PacketId.RoomLeaveNtf, OnRoomLeaveNtf);
            network.SetHandler<RoomCloseNtf>(PacketId.RoomCloseNtf, OnRoomCloseNtf);
            network.Disconnected += OnDisconnected;

            PointOmokStartNtf start = SceneFlow.TakePointOmokStart();
            if (start == null)
            {
                Debug.LogError("[PointOmok] 시작 알림이 없습니다. SceneFlow.GoToPointOmok으로 들어와야 합니다.", this);
                SceneFlow.BackToRoom();
                return;
            }
            Begin(start);
        }

        private void OnDisable()
        {
            leaveButton.onClick.RemoveListener(OnLeaveClicked);
            selectSubmitButton.onClick.RemoveListener(OnSelectSubmitClicked);
            zoom.Tapped -= OnBoardTapped;
            bidPanel.Submitted -= OnBidSubmitted;
            bidPanel.PointsChanged -= OnBidPointsChanged;
            resultPanel.Confirmed -= OnResultConfirmed;

            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.RemoveHandler(PacketId.PointOmokStartNtf);
                network.RemoveHandler(PacketId.PointOmokTurnNtf);
                network.RemoveHandler(PacketId.PointOmokSelectRes);
                network.RemoveHandler(PacketId.PointOmokSelectNtf);
                network.RemoveHandler(PacketId.PointOmokBidRes);
                network.RemoveHandler(PacketId.PointOmokResultNtf);
                network.RemoveHandler(PacketId.PointOmokEndNtf);
                network.RemoveHandler(PacketId.RoomLeaveRes);
                network.RemoveHandler(PacketId.RoomJoinNtf);
                network.RemoveHandler(PacketId.RoomLeaveNtf);
                network.RemoveHandler(PacketId.RoomCloseNtf);
                network.Disconnected -= OnDisconnected;
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused)
            {
                // 앱이 뒤에 있던 동안 온 알림을 처리할 시간을 준다.
                silenceDeadline = Mathf.Max(silenceDeadline, Time.unscaledTime + SilenceLimitSeconds);
            }
        }

        private void Update()
        {
            UpdateTimer();

            if (IsOver(selectResDeadline))
            {
                DisconnectByTimeout("PointOmokSelectRes 응답 시간 초과");
            }
            else if (IsOver(bidResDeadline))
            {
                DisconnectByTimeout("PointOmokBidRes 응답 시간 초과");
            }
            else if (IsOver(leaveResDeadline))
            {
                DisconnectByTimeout("RoomLeaveRes 응답 시간 초과");
            }
            else if (phase != Phase.Finished && IsOver(silenceDeadline))
            {
                DisconnectByTimeout("포인트오목 알림 시간 초과");
            }
        }

        // ---- 시작과 턴 ----

        private void Begin(PointOmokStartNtf start)
        {
            Debug.Log($"[PointOmok] 게임 시작: 내 돌={start.MyStone}, 상대={start.OpponentNickname}");
            myStone = start.MyStone;
            myStoneImage.sprite = board.StoneSprite(myStone);
            opponentStoneImage.sprite = board.StoneSprite(myStone == PointOmokStone.Black ? PointOmokStone.White : PointOmokStone.Black);
            bidPanel.SetBadges(board.MarkSprite, BoardView.BidColors);
            myInfoText.text = "나";
            opponentInfoText.text = start.OpponentNickname;
            turnText.text = "게임 시작";
            guideText.text = "";
            EnterPhase(Phase.Waiting, 0);
            ShowWait("게임을 준비하는 중이에요.");
        }

        // 결과를 보는 중에 방장이 다시 시작했다 (재대결).
        private void OnStartNtf(PointOmokStartNtf ntf)
        {
            if (leaveResDeadline != null)
            {
                return; // 나가는 중이다. 곧 RoomLeaveRes가 온다
            }
            SceneFlow.GoToPointOmok(ntf);
        }

        private void OnTurnNtf(PointOmokTurnNtf ntf)
        {
            bool mine = ntf.Selector == myStone;
            turn = ntf.Turn;
            myPoints = (int)ntf.MyPoints;
            ShowRemaining(myPoints);
            turnText.text = mine ? $"{turn}턴 · 내가 고를 차례" : $"{turn}턴 · 상대가 고를 차례";
            picker.Clear();
            openCells = Array.Empty<Vector2Int>();
            EnterPhase(mine ? Phase.Selecting : Phase.OpponentSelecting, ntf.TimeLimitSeconds);
            if (mine)
            {
                ShowLower(selectPanel);
                RefreshSelect();
            }
            else
            {
                board.ShowPicked(openCells);
                board.ShowCandidates(openCells);
                ShowWait("상대가 칸을 고르는 중이에요.");
            }
        }

        // ---- 칸 고르기 ----

        private void OnBoardTapped(Vector2 point)
        {
            if (phase != Phase.Selecting || !CanAct || !board.TryGetCell(point, out Vector2Int cell))
            {
                return;
            }
            if (picker.Toggle(cell))
            {
                guideText.text = "";
                RefreshSelect();
            }
            else if (picker.Picked.Count == 0 && stones[cell.x, cell.y] == PointOmokStone.None)
            {
                guideText.text = "여기서는 빈칸 3개를 이을 수 없어요.";
            }
        }

        private void RefreshSelect()
        {
            board.ShowPicked(picker.Picked);
            board.ShowCandidates(CanAct ? picker.Candidates() : new List<Vector2Int>());
            if (submitted)
            {
                selectText.text = "제출했어요.";
            }
            else if (timeOver)
            {
                selectText.text = "시간이 지나서 서버가 대신 골라요.";
            }
            else
            {
                selectText.text = $"이어진 빈칸 3개를 골라 주세요. ({picker.Picked.Count}/{CellPicker.PickCount})";
            }
            selectSubmitButton.interactable = CanAct && picker.IsComplete;
        }

        private void OnSelectSubmitClicked()
        {
            if (phase != Phase.Selecting || !CanAct || !picker.IsComplete)
            {
                return;
            }
            var req = new PointOmokSelectReq { Turn = turn };
            req.Cells.AddRange(picker.Picked.Select(cell => new PointOmokCell { X = (uint)cell.x, Y = (uint)cell.y }));
            if (!Send(PacketId.PointOmokSelectReq, req))
            {
                return;
            }
            submitted = true;
            selectResDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            RefreshSelect();
        }

        private void OnSelectRes(PointOmokSelectRes res)
        {
            selectResDeadline = null;
            if (!IsRejected(res.Result) || phase != Phase.Selecting)
            {
                return;
            }
            submitted = false;
            guideText.text = res.Result == ErrorCode.CellInvalid
                ? "고를 수 없는 칸이에요. 다시 골라 주세요."
                : $"칸을 제출하지 못했어요. (오류: {res.Result})";
            RefreshSelect();
        }

        // ---- 포인트 걸기 ----

        private void OnSelectNtf(PointOmokSelectNtf ntf)
        {
            turn = ntf.Turn;
            Vector2Int[] cells = ntf.Cells.Select(ToVector).ToArray();
            serverOrder = OrderByPosition(cells);
            openCells = serverOrder.Select(index => cells[index]).ToArray();
            turnText.text = $"{turn}턴 · 포인트 걸기";
            guideText.text = "";
            board.ShowCandidates(Array.Empty<Vector2Int>());
            board.ShowRecent(Array.Empty<Vector2Int>());
            zoom.Reveal(openCells.Select(board.CellCenter).ToArray());
            EnterPhase(Phase.Bidding, ntf.TimeLimitSeconds);
            ShowLower(bidPanel.gameObject);
            bidPanel.Begin(myPoints); // 판의 칸 표시는 OnBidPointsChanged에서 그린다
            bidPanel.SetInteractable(CanAct);
        }

        private void OnBidPointsChanged()
        {
            ShowRemaining(bidPanel.Remaining);
            board.ShowBids(openCells, bidPanel.Points);
        }

        // 서버는 선이 고른 순서대로 칸을 보낸다. 버튼의 왼쪽, 오른쪽이 판과 맞도록
        // 왼쪽 칸부터, 세로줄이면 위 칸부터 늘어놓는다. 결과는 cells의 번호다.
        private static int[] OrderByPosition(IReadOnlyList<Vector2Int> cells)
        {
            return Enumerable.Range(0, cells.Count).OrderBy(i => cells[i].x).ThenBy(i => cells[i].y).ToArray();
        }

        // 건 포인트를 서버가 보낸 칸의 순서로 되돌린다.
        private uint[] PointsInServerOrder()
        {
            var points = new uint[serverOrder.Length];
            for (int i = 0; i < points.Length; i++)
            {
                points[serverOrder[i]] = (uint)bidPanel.Points[i];
            }
            return points;
        }

        private void ShowRemaining(int points)
        {
            myInfoText.text = $"나 · 남은 포인트 {points}";
        }

        private void OnBidSubmitted()
        {
            if (phase != Phase.Bidding || !CanAct)
            {
                return;
            }
            var req = new PointOmokBidReq { Turn = turn };
            req.Points.AddRange(PointsInServerOrder());
            if (!Send(PacketId.PointOmokBidReq, req))
            {
                return;
            }
            submitted = true;
            bidResDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            bidPanel.SetInteractable(false);
        }

        private void OnBidRes(PointOmokBidRes res)
        {
            bidResDeadline = null;
            if (phase != Phase.Bidding)
            {
                return;
            }
            if (res.Result == ErrorCode.None)
            {
                ShowWait($"상대를 기다리는 중이에요.\n건 포인트: {string.Join(", ", bidPanel.Points)}");
                return;
            }
            if (!IsRejected(res.Result))
            {
                return;
            }
            submitted = false;
            guideText.text = res.Result == ErrorCode.PointInvalid
                ? "걸 수 없는 포인트예요. 다시 걸어 주세요."
                : $"포인트를 제출하지 못했어요. (오류: {res.Result})";
            bidPanel.SetInteractable(CanAct);
        }

        // ---- 턴 결과와 종료 ----

        private void OnResultNtf(PointOmokResultNtf ntf)
        {
            if (ntf.Stones.Count != openCells.Count)
            {
                Debug.LogError($"[PointOmok] 놓인 돌의 수가 고른 칸의 수와 다릅니다: {ntf.Stones.Count}/{openCells.Count}");
                return;
            }
            for (int i = 0; i < openCells.Count; i++)
            {
                PointOmokStone stone = ntf.Stones[serverOrder[i]];
                stones[openCells[i].x, openCells[i].y] = stone;
                board.PlaceStone(openCells[i], stone);
            }
            board.ShowPicked(Array.Empty<Vector2Int>());
            board.ShowRecent(openCells);
            int mine = ntf.Stones.Count(stone => stone == myStone);
            guideText.text = $"내 돌 {mine}개, 상대 돌 {ntf.Stones.Count - mine}개가 놓였어요.";
            EnterPhase(Phase.Waiting, 0); // 이어서 TurnNtf나 EndNtf가 온다
        }

        private void OnEndNtf(PointOmokEndNtf ntf)
        {
            Debug.Log($"[PointOmok] 게임 종료: 이긴 돌={ntf.Winner}, 이유={ntf.Reason}, 줄={ntf.Lines.Count}");
            foreach (PointOmokLine line in ntf.Lines)
            {
                board.AddFiveLine(ToVector(line.Cells[0]), ToVector(line.Cells[line.Cells.Count - 1]));
            }
            board.ShowCandidates(Array.Empty<Vector2Int>());
            board.ShowPicked(Array.Empty<Vector2Int>());
            leavePopup.Close();
            leaveButton.gameObject.SetActive(false); // 결과를 확인하면 방으로 돌아가고, 나가기는 방에서 한다
            turnText.text = "게임 종료";
            guideText.text = "";
            EnterPhase(Phase.Finished, 0);
            ShowLower(resultPanel.gameObject);
            resultPanel.SetResult(ResultTitle(ntf.Winner), ResultReason(ntf));
        }

        private string ResultTitle(PointOmokStone winner)
        {
            if (winner == PointOmokStone.None)
            {
                return "무승부";
            }
            return winner == myStone ? "승리!" : "패배";
        }

        private string ResultReason(PointOmokEndNtf ntf)
        {
            switch (ntf.Reason)
            {
                case PointOmokEndReason.Five:
                    int mine = ntf.Lines.Count(line => stones[line.Cells[0].X, line.Cells[0].Y] == myStone);
                    int opponent = ntf.Lines.Count - mine;
                    if (mine > 0 && opponent > 0)
                    {
                        return mine == opponent
                            ? "둘 다 오목을 만들어서 칸을 고르지 않은 쪽이 이겼어요."
                            : "둘 다 오목을 만들어서 오목이 더 많은 쪽이 이겼어요.";
                    }
                    return mine > 0 ? "오목을 만들었어요." : "상대가 오목을 만들었어요.";
                case PointOmokEndReason.NoSpace:
                    return "이어진 빈칸 3개가 더 없어요.";
                case PointOmokEndReason.OpponentLeft:
                    return "상대가 게임에서 나갔어요.";
                default:
                    return "";
            }
        }

        private void OnResultConfirmed()
        {
            if (roomClosed)
            {
                SceneFlow.GoToLobby(RoomClosedMessage);
            }
            else
            {
                SceneFlow.BackToRoom();
            }
        }

        // ---- 나가기와 방 알림 ----

        private void OnLeaveClicked()
        {
            leavePopup.Open("지금 나가면 져요.\n나갈까요?", Leave);
        }

        private void Leave()
        {
            if (leaveResDeadline != null || phase == Phase.Finished || !Send(PacketId.RoomLeaveReq, new RoomLeaveReq()))
            {
                return;
            }
            leaveResDeadline = Time.unscaledTime + ResponseTimeoutSeconds;
            leaveButton.interactable = false;
            RefreshInputs();
        }

        private void OnRoomLeaveRes(RoomLeaveRes res)
        {
            if (leaveResDeadline == null)
            {
                return; // 기다리지 않던 응답은 무시한다
            }
            leaveResDeadline = null;
            // 방장과 거의 동시에 나가면 NOT_IN_ROOM이 올 수 있다. 이미 방에서 나온 것이므로 로비로 간다 (PROTOCOL.md 4장).
            if (res.Result == ErrorCode.None || res.Result == ErrorCode.NotInRoom)
            {
                SceneFlow.GoToLobby();
                return;
            }
            Debug.LogWarning($"[PointOmok] 방 나가기 실패: {res.Result}");
            guideText.text = $"방에서 나가지 못했어요. (오류: {res.Result})";
            leaveButton.interactable = true;
            RefreshInputs();
        }

        // 게임이 끝나면 방이 바로 대기 중이 되므로, 결과를 보는 중에도 다른 사람이 들어오거나 나갈 수 있다.
        private void OnRoomJoinNtf(RoomJoinNtf ntf)
        {
            RoomSession.AddMember(ntf.Nickname);
        }

        private void OnRoomLeaveNtf(RoomLeaveNtf ntf)
        {
            RoomSession.RemoveMember(ntf.Nickname);
        }

        private void OnRoomCloseNtf(RoomCloseNtf ntf)
        {
            roomClosed = true;
            if (phase != Phase.Finished) // 종료 알림이 항상 먼저 오므로 보통 여기로 오지 않는다
            {
                SceneFlow.GoToLobby(RoomClosedMessage);
            }
        }

        // ---- 단계와 시간 ----

        private void EnterPhase(Phase next, uint timeLimitSeconds)
        {
            phase = next;
            submitted = false;
            timeOver = false;
            phaseDeadline = Time.unscaledTime + timeLimitSeconds;
            silenceDeadline = phaseDeadline + SilenceLimitSeconds;
            shownSeconds = -1;
            UpdateTimer();
        }

        private void UpdateTimer()
        {
            if (phase == Phase.Waiting || phase == Phase.Finished)
            {
                timerText.text = "";
                return;
            }
            int seconds = Mathf.Max(0, Mathf.CeilToInt(phaseDeadline - Time.unscaledTime));
            if (seconds == shownSeconds)
            {
                return;
            }
            shownSeconds = seconds;
            timerText.text = $"{seconds / 60}:{seconds % 60:00}";
            timerText.color = seconds <= WarningSeconds ? WarningColor : timerColor;
            if (seconds == 0)
            {
                timeOver = true;
                RefreshInputs();
            }
        }

        private void RefreshInputs()
        {
            if (phase == Phase.Selecting)
            {
                RefreshSelect();
            }
            else if (phase == Phase.Bidding)
            {
                bidPanel.SetInteractable(CanAct);
            }
        }

        private void ShowLower(GameObject panel)
        {
            selectPanel.SetActive(panel == selectPanel);
            bidPanel.gameObject.SetActive(panel == bidPanel.gameObject);
            waitText.gameObject.SetActive(panel == waitText.gameObject);
            resultPanel.gameObject.SetActive(panel == resultPanel.gameObject);
        }

        private void ShowWait(string text)
        {
            waitText.text = text;
            ShowLower(waitText.gameObject);
        }

        // ---- 공통 ----

        // 시간 초과와 거의 동시에 보낸 요청은 GAME_PHASE_INVALID를 받는다.
        // 오류로 보여 주지 않고 이어서 오는 알림을 따른다 (PROTOCOL.md "포인트오목 진행").
        private static bool IsRejected(ErrorCode result)
        {
            if (result == ErrorCode.None || result == ErrorCode.GamePhaseInvalid)
            {
                return false;
            }
            Debug.LogWarning($"[PointOmok] 요청 거절: {result}");
            return true;
        }

        private static Vector2Int ToVector(PointOmokCell cell)
        {
            return new Vector2Int((int)cell.X, (int)cell.Y);
        }

        private static bool Send(PacketId id, Google.Protobuf.IMessage message)
        {
            NetworkManager network = NetworkManager.Instance;
            return network != null && network.Send(id, message); // 연결이 끊겼으면 OnDisconnected에서 로그인 화면으로 돌아간다
        }

        private static bool IsOver(float? deadline)
        {
            return deadline != null && Time.unscaledTime >= deadline.Value;
        }

        private void DisconnectByTimeout(string reason)
        {
            timedOut = true;
            selectResDeadline = null; // 다음 Update에서 다시 끊지 않게 한다
            bidResDeadline = null;
            leaveResDeadline = null;
            silenceDeadline = float.PositiveInfinity;
            NetworkManager network = NetworkManager.Instance;
            if (network != null)
            {
                network.Disconnect(reason); // 화면 이동은 OnDisconnected에서 한다
            }
        }

        private void OnDisconnected(string reason)
        {
            SceneFlow.GoToLogin(timedOut ? TimedOutMessage : DisconnectedMessage);
        }
    }
}
