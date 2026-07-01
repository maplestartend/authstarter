#!/usr/bin/env bash
#
# AuthStarter 程式碼覆蓋率：收集 → 合併報告 → ratchet gate（本機與 CI 共用；Windows 以 Git Bash 執行）。
#
# 收集器＝ Microsoft.Testing.Extensions.CodeCoverage（MTP 原生；本專案測試跑在 Microsoft.Testing.Platform 上，
# 故用 MTP 原生覆蓋率擴充而非 VSTest 時代的 coverlet collector）。合併與門檻報告用 ReportGenerator（local tool）。
#
# 用法：scripts/coverage.sh [LINE_MIN] [BRANCH_MIN]
#   LINE_MIN   行覆蓋率門檻（百分比，預設 85）
#   BRANCH_MIN 分支覆蓋率門檻（百分比，預設 75）
#   環境變數 COVERAGE_CONFIG 可指定建置組態（預設 Debug）。
#
# 門檻策略＝ratchet：設在略低於目前實測值（line ~89% / branch ~79%），鎖住現況、防止退化；
# 覆蓋率提升後可同步調高門檻。需 Docker（整合測試以 Testcontainers 啟 postgres:17）。
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

LINE_MIN="${1:-85}"
BRANCH_MIN="${2:-75}"
CONFIG="${COVERAGE_CONFIG:-Debug}"
REPORT_DIR="artifacts/coverage/report"

PROJECTS=(
  Domain.UnitTests
  Application.UnitTests
  Infrastructure.UnitTests
  Infrastructure.IntegrationTests
  Api.IntegrationTests
)

# 收集前清掉所有舊的 TestResults，避免上一輪（或已移出 PROJECTS 的專案）殘留的 cobertura 被靜默併入而灌水覆蓋率。
echo ">> 清除舊的覆蓋率輸出（tests/**/TestResults）..."
find tests -type d -name TestResults -prune -exec rm -rf {} + 2>/dev/null || true

echo ">> 收集覆蓋率（$CONFIG）..."
reports=()
for proj in "${PROJECTS[@]}"; do
  echo "   - $proj"
  # --minimum-expected-tests 1：MTP runner 至少要實際跑到 1 個測試，否則 fail——防「runner 誤判
  # 零測試卻回成功」造成的覆蓋率假綠（呼應 .slnx 聚合偶發零測試的坑）。
  dotnet test "tests/AuthStarter.$proj" -c "$CONFIG" -- \
    --minimum-expected-tests 1 \
    --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml
  report="tests/AuthStarter.$proj/bin/$CONFIG/net10.0/TestResults/coverage.cobertura.xml"
  # 斷言每個 PROJECTS 都確實產出報告（否則 reportgenerator 會少併一份、aggregate 失真）。
  if [ ! -f "$report" ]; then
    echo "❌ 預期的覆蓋率報告不存在：$report"
    exit 1
  fi
  reports+=("$report")
done

# -reports 依 PROJECTS 顯式列舉（與收集端同一來源），不用萬用字元，避免吃進孤兒/殘留檔。
reports_arg="$(IFS=';'; echo "${reports[*]}")"

echo ">> 合併報告（只納入 4 個 src 組件，排除測試組件、EF migrations 與生成碼）..."
dotnet reportgenerator \
  "-reports:${reports_arg}" \
  "-targetdir:$REPORT_DIR" \
  "-reporttypes:TextSummary;Html;Cobertura" \
  "-assemblyfilters:+AuthStarter.Domain;+AuthStarter.Application;+AuthStarter.Infrastructure;+AuthStarter.Api" \
  "-classfilters:-Microsoft.*;-System.*" \
  "-filefilters:-**/Migrations/**"

SUMMARY="$REPORT_DIR/Summary.txt"
echo
cat "$SUMMARY"
echo

# 從 TextSummary 取出總行／分支覆蓋率（百分比數字）。
line="$(grep -oE 'Line coverage: [0-9.]+' "$SUMMARY" | grep -oE '[0-9.]+' | head -1)"
branch="$(grep -oE 'Branch coverage: [0-9.]+' "$SUMMARY" | grep -oE '[0-9.]+' | head -1)"

echo ">> Gate：line >= ${LINE_MIN}%（實測 ${line}%）、branch >= ${BRANCH_MIN}%（實測 ${branch}%）"

fail=0
if awk "BEGIN{exit !(${line} < ${LINE_MIN})}"; then
  echo "❌ 行覆蓋率 ${line}% 低於門檻 ${LINE_MIN}%"
  fail=1
fi
if awk "BEGIN{exit !(${branch} < ${BRANCH_MIN})}"; then
  echo "❌ 分支覆蓋率 ${branch}% 低於門檻 ${BRANCH_MIN}%"
  fail=1
fi

if [ "$fail" -ne 0 ]; then
  echo "覆蓋率 gate 未通過。"
  exit 1
fi

echo "✅ 覆蓋率 gate 通過。HTML 報告：${REPORT_DIR}/index.html"
