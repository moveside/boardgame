// 포인트오목 규칙(src/point_omok) 단위 테스트. 서버 없이 실행한다.
// 실패가 하나라도 있으면 종료 코드 1을 돌려준다.

#include "point_omok.h"

#include <algorithm>
#include <initializer_list>
#include <print>
#include <random>
#include <source_location>
#include <string_view>

using namespace omok;
using Result = Judgement::Result;

namespace {

int failures = 0;
int checks = 0;

void check(bool ok, std::string_view what,
           const std::source_location &where = std::source_location::current()) {
    ++checks;
    if (!ok) {
        ++failures;
        std::println("FAIL  {}:{}  {}", where.file_name(), where.line(), what);
    }
}

void placeAll(Board &board, Stone stone, std::initializer_list<Cell> cells) {
    for (const Cell cell : cells) {
        board.place(cell, stone);
    }
}

// start부터 direction 방향으로 count개를 놓는다.
void placeRun(Board &board, Stone stone, Cell start, Cell direction, int count) {
    for (int i = 0; i < count; ++i) {
        board.place({start.x + direction.x * i, start.y + direction.y * i}, stone);
    }
}

void testSelectable() {
    Board board;
    check(board.isSelectable({{{0, 0}, {1, 0}, {2, 0}}}), "가로");
    check(board.isSelectable({{{5, 5}, {5, 6}, {5, 7}}}), "세로");
    check(board.isSelectable({{{5, 5}, {6, 6}, {7, 7}}}), "대각선 ↘");
    check(board.isSelectable({{{5, 7}, {6, 6}, {7, 5}}}), "대각선 ↗");
    check(board.isSelectable({{{16, 18}, {17, 18}, {18, 18}}}), "오른쪽 아래 끝");
    check(board.isSelectable({{{2, 0}, {0, 0}, {1, 0}}}), "순서가 섞임");
    check(board.isSelectable({{{7, 5}, {5, 7}, {6, 6}}}), "대각선 ↗ 순서가 섞임");

    check(!board.isSelectable({{{0, 0}, {1, 0}, {3, 0}}}), "사이가 빔");
    check(!board.isSelectable({{{0, 0}, {2, 0}, {4, 0}}}), "한 칸씩 건너뜀");
    check(!board.isSelectable({{{0, 0}, {1, 0}, {1, 1}}}), "꺾임");
    check(!board.isSelectable({{{0, 0}, {1, 2}, {2, 4}}}), "네 방향이 아님");
    check(!board.isSelectable({{{0, 0}, {0, 0}, {0, 0}}}), "모두 같은 칸");
    check(!board.isSelectable({{{0, 0}, {1, 0}, {1, 0}}}), "두 칸이 같음");
    check(!board.isSelectable({{{17, 0}, {18, 0}, {19, 0}}}), "오른쪽 판 밖");
    check(!board.isSelectable({{{-1, 0}, {0, 0}, {1, 0}}}), "왼쪽 판 밖");
    check(!board.isSelectable({{{0, 17}, {0, 18}, {0, 19}}}), "아래 판 밖");

    board.place({1, 0}, Stone::Black);
    check(!board.isSelectable({{{0, 0}, {1, 0}, {2, 0}}}), "돌이 있는 칸");
    check(!board.isSelectable({{{0, 0}, {2, 0}, {3, 0}}}), "돌을 건너뜀");
    check(board.isSelectable({{{2, 0}, {3, 0}, {4, 0}}}), "돌 바로 옆");
}

void testSelectableCells() {
    Board board;
    // 가로와 세로는 17×19, 대각선은 17×17씩
    check(board.selectableCells().size() == 2 * 17 * 19 + 2 * 17 * 17, "빈 판에서 고를 수 있는 수");
    check(std::ranges::all_of(board.selectableCells(),
                              [&](const Cells &cells) { return board.isSelectable(cells); }),
          "모두 isSelectable을 만족");
}

void testPoints() {
    check(isValidBid({1, 1, 1}, 10), "최소 3포인트");
    check(isValidBid({5, 4, 1}, 10), "모두 사용");
    check(!isValidBid({5, 5, 1}, 10), "합계 초과");
    check(!isValidBid({0, 5, 5}, 10), "0포인트 칸");
    check(!isValidBid({0, 0, 0}, 10), "모두 0포인트");
    check(!isValidBid({4294967295U, 1, 2}, 10), "32비트로 더하면 2가 되는 값");
    check(!isValidBid({2147483648U, 2147483648U, 3}, 10), "32비트로 더하면 3이 되는 값");

    check(nextPoints(10, {5, 4, 1}) == 10, "모두 쓰면 10");
    check(nextPoints(10, {2, 2, 1}) == 12, "5 남으면 12 (소수점 버림)");
    // 최소만 쓰면 10 → 13 → 15 → 16 → 16
    std::uint32_t held = kPointsPerTurn;
    for (const std::uint32_t expected : {13U, 15U, 16U, 16U}) {
        held = nextPoints(held, {1, 1, 1});
        check(held == expected, "최소만 쓸 때의 다음 포인트");
    }
}

void testStoneFor() {
    check(stoneFor(3, 2, Stone::Black) == Stone::Black, "흑이 더 많음");
    check(stoneFor(2, 3, Stone::Black) == Stone::White, "백이 더 많음");
    check(stoneFor(2, 2, Stone::Black) == Stone::White, "같고 흑이 선이면 백");
    check(stoneFor(2, 2, Stone::White) == Stone::Black, "같고 백이 선이면 흑");
}

void testFiveDirections() {
    for (const Cell direction : {Cell{1, 0}, Cell{0, 1}, Cell{1, 1}, Cell{1, -1}}) {
        for (const Stone stone : {Stone::Black, Stone::White}) {
            for (int length = 4; length <= 7; ++length) {
                Board board;
                placeRun(board, stone, {6, 9}, direction, length);
                const auto judgement = judge(board, Stone::Black);
                if (length == 5) {
                    check(judgement.result == Result::Five, "정확히 5개면 오목");
                    check(judgement.winner == stone, "오목을 만든 쪽이 승리");
                    check(judgement.lines.size() == 1 && judgement.lines[0].front() == Cell{6, 9},
                          "오목이 된 줄의 시작");
                    check(judgement.lines.size() == 1 &&
                              judgement.lines[0].back() ==
                                  Cell{6 + direction.x * 4, 9 + direction.y * 4},
                          "오목이 된 줄의 끝");
                } else {
                    check(judgement.result == Result::Continue, "4, 6, 7개는 오목이 아님");
                }
            }
        }
    }
}

void testFiveAtEdges() {
    const auto isFive = [](Cell start, Cell direction) {
        Board board;
        placeRun(board, Stone::White, start, direction, 5);
        return judge(board, Stone::White).winner == Stone::White;
    };
    check(isFive({0, 0}, {1, 0}), "위쪽 끝 가로");
    check(isFive({14, 18}, {1, 0}), "아래쪽 끝 가로");
    check(isFive({18, 14}, {0, 1}), "오른쪽 끝 세로");
    check(isFive({14, 14}, {1, 1}), "오른쪽 아래 끝 대각선");
    check(isFive({14, 4}, {1, -1}), "오른쪽 위 끝 대각선");

    // 줄이 다음 행으로 이어진 것으로 세면 안 된다.
    Board board;
    placeAll(board, Stone::Black, {{16, 3}, {17, 3}, {18, 3}, {0, 4}, {1, 4}});
    check(judge(board, Stone::Black).result == Result::Continue, "행이 바뀌면 이어지지 않음");
}

void testFiveBlocked() {
    // 양 끝이 막혀도 정확히 5개면 오목이다.
    Board board;
    placeRun(board, Stone::Black, {5, 5}, {1, 0}, 5);
    placeAll(board, Stone::White, {{4, 5}, {10, 5}});
    check(judge(board, Stone::Black).winner == Stone::Black, "양 끝이 막힌 오목");

    // docs/games/point-omok.md 4장의 예
    Board example;
    placeRun(example, Stone::Black, {3, 3}, {1, 0}, 3);
    Board six = example;
    placeRun(six, Stone::Black, {6, 3}, {1, 0}, 3);
    check(judge(six, Stone::Black).result == Result::Continue, "흑 3개 옆에 흑 3개면 육목");
    Board five = example;
    placeRun(five, Stone::Black, {6, 3}, {1, 0}, 2);
    five.place({8, 3}, Stone::White);
    check(judge(five, Stone::Black).winner == Stone::Black, "흑 3개 옆에 흑 2개면 오목");
}

void testSixAndFive() {
    // 가로는 6개, 세로는 5개. 세로만 오목으로 인정한다.
    Board board;
    placeRun(board, Stone::Black, {3, 5}, {1, 0}, 6);
    placeRun(board, Stone::Black, {3, 5}, {0, 1}, 5);
    const auto judgement = judge(board, Stone::Black);
    check(judgement.winner == Stone::Black, "육목과 오목이 함께 생기면 오목 인정");
    check(judgement.lines.size() == 1 && judgement.lines[0].back() == Cell{3, 9}, "세로 줄만 셈");
}

void testBothFive() {
    // 흑 한 줄, 백 한 줄: 선이 아닌 쪽이 이긴다.
    Board board;
    placeRun(board, Stone::Black, {0, 0}, {0, 1}, 5);
    placeRun(board, Stone::White, {2, 0}, {0, 1}, 5);
    check(judge(board, Stone::Black).winner == Stone::White, "줄 수가 같고 흑이 선이면 백 승리");
    check(judge(board, Stone::White).winner == Stone::Black, "줄 수가 같고 백이 선이면 흑 승리");
    check(judge(board, Stone::Black).lines.size() == 2, "두 색의 줄을 모두 돌려줌");

    // 흑이 한 줄 더 만들면 누가 선이든 흑이 이긴다.
    placeRun(board, Stone::Black, {10, 10}, {1, 0}, 5);
    check(judge(board, Stone::Black).winner == Stone::Black, "흑 2줄, 백 1줄, 흑이 선");
    check(judge(board, Stone::White).winner == Stone::Black, "흑 2줄, 백 1줄, 백이 선");
    check(judge(board, Stone::White).lines.size() == 3, "모든 줄을 돌려줌");

    // 한 돌에서 두 방향으로 오목이 되면 두 줄로 센다.
    Board cross;
    placeRun(cross, Stone::White, {5, 5}, {1, 0}, 5);
    placeRun(cross, Stone::White, {7, 3}, {0, 1}, 5);
    placeRun(cross, Stone::Black, {0, 12}, {1, 0}, 5);
    check(judge(cross, Stone::Black).lines.size() == 3, "교차한 오목은 두 줄");
    check(judge(cross, Stone::White).winner == Stone::White, "백 2줄, 흑 1줄");
}

// 오목도, 이어진 빈칸 3개도 없는 판을 만든다.
// 두 칸씩 묶어 색을 번갈아 놓아 어느 방향으로도 같은 색이 5개 이상 이어지지 않는다.
Board makeFullBoard() {
    Board board;
    for (int y = 0; y < kBoardSize; ++y) {
        for (int x = 0; x < kBoardSize; ++x) {
            board.place({x, y}, (x + y * 2) % 4 < 2 ? Stone::Black : Stone::White);
        }
    }
    return board;
}

void testNoSpace() {
    Board board = makeFullBoard();
    check(judge(board, Stone::Black).result == Result::NoSpace, "빈칸이 없으면 무승부");
    check(judge(board, Stone::Black).winner == Stone::None, "무승부는 승자가 없음");

    placeAll(board, Stone::None, {{0, 0}, {1, 0}, {3, 0}, {4, 0}, {10, 10}});
    check(judge(board, Stone::Black).result == Result::NoSpace, "이어진 빈칸이 2개뿐이면 무승부");

    board.place({2, 0}, Stone::None);
    check(judge(board, Stone::Black).result == Result::Continue, "이어진 빈칸 3개가 있으면 계속");
}

// 무작위로 끝까지 진행해도 규칙이 깨지지 않는지 본다.
void testRandomGames() {
    std::mt19937 rng(20261212); // 실패를 다시 볼 수 있게 고정한 값
    int five = 0;
    for (int game = 0; game < 30; ++game) {
        Board board;
        Stone selector = Stone::Black;
        std::uint32_t black = kPointsPerTurn;
        std::uint32_t white = kPointsPerTurn;
        const auto randomBid = [&](std::uint32_t held) {
            Points bid{1, 1, 1};
            for (auto extra = rng() % (held - 2); extra > 0; --extra) {
                ++bid[rng() % bid.size()];
            }
            return bid;
        };
        int turn = 1;
        for (;; ++turn) {
            const auto candidates = board.selectableCells();
            const Cells cells = candidates[rng() % candidates.size()];
            const Points blackBid = randomBid(black);
            const Points whiteBid = randomBid(white);
            check(isValidBid(blackBid, black) && isValidBid(whiteBid, white), "무작위 포인트");
            for (std::size_t i = 0; i < cells.size(); ++i) {
                board.place(cells[i], stoneFor(blackBid[i], whiteBid[i], selector));
            }
            black = nextPoints(black, blackBid);
            white = nextPoints(white, whiteBid);
            check(10 <= black && black <= 16 && 10 <= white && white <= 16, "포인트는 10~16");

            const auto judgement = judge(board, selector);
            if (judgement.result != Result::Continue) {
                five += judgement.result == Result::Five;
                check((judgement.result == Result::Five) == (judgement.winner != Stone::None),
                      "오목이면 승자가 있고 무승부면 없음");
                break;
            }
            selector = opponentOf(selector);
        }
        check(turn <= kBoardSize * kBoardSize / 3, "돌을 놓을 수 있는 턴 안에 끝남");
    }
    check(five > 0, "무작위 게임에서 오목이 한 번은 나옴");
}

} // namespace

int main() {
    testSelectable();
    testSelectableCells();
    testPoints();
    testStoneFor();
    testFiveDirections();
    testFiveAtEdges();
    testFiveBlocked();
    testSixAndFive();
    testBothFive();
    testNoSpace();
    testRandomGames();

    std::println("포인트오목 규칙 테스트: {}개 중 {}개 실패", checks, failures);
    return failures == 0 ? 0 : 1;
}
