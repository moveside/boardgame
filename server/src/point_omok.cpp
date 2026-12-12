#include "point_omok.h"

#include <algorithm>
#include <tuple>
#include <utility>

namespace omok {

namespace {

// 가로, 세로, 두 대각선. 반대 방향은 같은 줄이므로 넣지 않는다.
constexpr std::array<Cell, 4> kDirections = {{{1, 0}, {0, 1}, {1, 1}, {1, -1}}};

Cell moved(Cell from, Cell direction, int steps) {
    return {from.x + direction.x * steps, from.y + direction.y * steps};
}

} // namespace

Stone opponentOf(Stone stone) {
    switch (stone) {
    case Stone::Black:
        return Stone::White;
    case Stone::White:
        return Stone::Black;
    default:
        return Stone::None;
    }
}

// ===== 판 =====

bool Board::isInside(Cell cell) {
    return 0 <= cell.x && cell.x < kBoardSize && 0 <= cell.y && cell.y < kBoardSize;
}

std::size_t Board::indexOf(Cell cell) {
    return static_cast<std::size_t>(cell.y * kBoardSize + cell.x);
}

Stone Board::at(Cell cell) const { return isInside(cell) ? stones_[indexOf(cell)] : Stone::None; }

void Board::place(Cell cell, Stone stone) { stones_[indexOf(cell)] = stone; }

bool Board::isSelectable(Cells cells) const {
    // 판 안인지 먼저 본다. 아래 뺄셈이 넘치지 않는 것도 이 검사로 보장된다.
    const bool allEmpty = std::ranges::all_of(
        cells, [this](Cell cell) { return isInside(cell) && at(cell) == Stone::None; });
    if (!allEmpty) {
        return false;
    }

    // x, y 순으로 정렬하면 이웃한 칸의 차이가 kDirections 중 하나가 된다.
    std::ranges::sort(cells, {}, [](Cell cell) { return std::tuple(cell.x, cell.y); });
    const Cell step{cells[1].x - cells[0].x, cells[1].y - cells[0].y};
    return std::ranges::contains(kDirections, step) && moved(cells[1], step, 1) == cells[2];
}

std::vector<Cells> Board::selectableCells() const {
    std::vector<Cells> result;
    for (int y = 0; y < kBoardSize; ++y) {
        for (int x = 0; x < kBoardSize; ++x) {
            for (const Cell direction : kDirections) {
                const Cell first{x, y};
                const Cells cells{first, moved(first, direction, 1), moved(first, direction, 2)};
                if (isSelectable(cells)) {
                    result.push_back(cells);
                }
            }
        }
    }
    return result;
}

std::vector<Line> Board::findFives(Stone stone) const {
    std::vector<Line> result;
    for (int y = 0; y < kBoardSize; ++y) {
        for (int x = 0; x < kBoardSize; ++x) {
            const Cell first{x, y};
            if (at(first) != stone) {
                continue;
            }
            for (const Cell direction : kDirections) {
                if (at(moved(first, direction, -1)) == stone) {
                    continue; // 이어진 줄의 중간이다. 줄의 시작에서만 센다
                }
                int length = 1;
                while (at(moved(first, direction, length)) == stone) {
                    ++length;
                }
                if (length != static_cast<int>(kFiveLength)) {
                    continue;
                }
                Line line;
                for (std::size_t i = 0; i < line.size(); ++i) {
                    line[i] = moved(first, direction, static_cast<int>(i));
                }
                result.push_back(line);
            }
        }
    }
    return result;
}

// ===== 포인트 =====

bool isValidBid(const Points &bid, std::uint32_t held) {
    std::uint64_t sum = 0; // 큰 값 세 개를 더해 32비트를 넘기는 속임수를 막는다
    for (const auto point : bid) {
        if (point == 0) {
            return false;
        }
        sum += point;
    }
    return sum <= held;
}

std::uint32_t nextPoints(std::uint32_t held, const Points &bid) {
    return kPointsPerTurn + (held - (bid[0] + bid[1] + bid[2])) / 2;
}

Stone stoneFor(std::uint32_t blackPoint, std::uint32_t whitePoint, Stone selector) {
    if (blackPoint == whitePoint) {
        return opponentOf(selector);
    }
    return blackPoint > whitePoint ? Stone::Black : Stone::White;
}

// ===== 승패 =====

Judgement judge(const Board &board, Stone selector) {
    auto lines = board.findFives(Stone::Black);
    const auto blackCount = lines.size();
    const auto whiteLines = board.findFives(Stone::White);
    lines.insert(lines.end(), whiteLines.begin(), whiteLines.end());

    if (!lines.empty()) {
        Stone winner = opponentOf(selector); // 줄 수가 같으면 선이 아닌 쪽
        if (blackCount != whiteLines.size()) {
            winner = blackCount > whiteLines.size() ? Stone::Black : Stone::White;
        }
        return {.result = Judgement::Result::Five, .winner = winner, .lines = std::move(lines)};
    }
    if (board.selectableCells().empty()) {
        return {.result = Judgement::Result::NoSpace, .winner = Stone::None, .lines = {}};
    }
    return {};
}

} // namespace omok
