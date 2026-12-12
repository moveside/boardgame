#pragma once

#include <array>
#include <cstddef>
#include <cstdint>
#include <vector>

// 포인트오목 규칙 (docs/games/point-omok.md). 네트워크와 proto를 쓰지 않는다.
// 턴 진행과 전송은 point_omok_game이 맡는다.
namespace omok {

inline constexpr int kBoardSize = 19;
inline constexpr std::size_t kCellsPerTurn = 3;     // 한 턴에 고르는 칸
inline constexpr std::size_t kFiveLength = 5;       // 오목 길이. 6개 이상은 오목이 아니다
inline constexpr std::uint32_t kPointsPerTurn = 10; // 매 턴 받는 포인트

enum class Stone : std::uint8_t { None, Black, White }; // 첫 선이 흑이다

// 흑이면 백, 백이면 흑.
Stone opponentOf(Stone stone);

// 왼쪽 위가 (0, 0). 클라이언트가 보낸 값을 그대로 담으므로 판 밖일 수 있다.
struct Cell {
    int x = 0;
    int y = 0;

    bool operator==(const Cell &) const = default;
};

using Cells = std::array<Cell, kCellsPerTurn>;
using Points = std::array<std::uint32_t, kCellsPerTurn>; // 칸마다 건 포인트
using Line = std::array<Cell, kFiveLength>;

class Board {
  public:
    // 판 밖이면 None.
    Stone at(Cell cell) const;
    // cell은 판 안이어야 한다.
    void place(Cell cell, Stone stone);

    // 세 칸이 모두 빈칸이고 한 방향으로 서로 붙어 있으면 true. 칸의 순서는 상관없다.
    bool isSelectable(Cells cells) const;
    // 고를 수 있는 모든 세 칸. 비어 있으면 더 놓을 곳이 없다.
    std::vector<Cells> selectableCells() const;
    // stone이 정확히 5개 이어진 모든 줄.
    std::vector<Line> findFives(Stone stone) const;

  private:
    static bool isInside(Cell cell);
    static std::size_t indexOf(Cell cell);

    static constexpr std::size_t kCellCount = kBoardSize * kBoardSize;

    std::array<Stone, kCellCount> stones_{};
};

// 칸마다 1 이상이고 합계가 held 이하면 true.
bool isValidBid(const Points &bid, std::uint32_t held);

// held에서 bid를 쓰고 난 다음 턴에 가질 포인트. bid는 isValidBid를 통과한 값이어야 한다.
std::uint32_t nextPoints(std::uint32_t held, const Points &bid);

// 한 칸에 놓을 돌. 포인트가 같으면 선이 아닌 쪽이다.
Stone stoneFor(std::uint32_t blackPoint, std::uint32_t whitePoint, Stone selector);

struct Judgement {
    enum class Result { Continue, Five, NoSpace };

    Result result = Result::Continue;
    Stone winner = Stone::None; // Five일 때만 채운다
    std::vector<Line> lines;    // 오목이 된 모든 줄 (두 색 모두)
};

// 세 칸에 돌을 모두 놓은 뒤에 부른다. selector는 이번 턴의 선.
Judgement judge(const Board &board, Stone selector);

} // namespace omok
