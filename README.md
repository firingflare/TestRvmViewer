# TestRvmViewer

TRIBON / AVEVA(PDMS, E3D)에서 추출한 **RVM** 파일을 보기 위한 Windows용 3D 뷰어입니다.
무료 오픈소스만 사용합니다: .NET Framework 4.7.2, WPF, [Helix Toolkit SharpDX](https://github.com/helix-toolkit/helix-toolkit) (MIT).

**Visual Studio 2017**에서 열고 빌드할 수 있도록 C# 7.3, 기존 형식(.csproj)으로 작성했습니다.

## 구성

```
src/RvmViewer.Core      RVM/ATT 파서, 프리미티브 테셀레이터, 색상별 배치 생성 (UI 무관, 크로스플랫폼)
src/RvmViewer.Wpf       WPF 뷰어 (트리 / 3D 뷰 / 속성 / 로그)
tools/RvmDump           명령줄 진단 도구 (구조·통계·경고 출력, OBJ 내보내기, 샘플 생성)
tests/RvmViewer.Core.Tests  단위 테스트 (xUnit, VS 테스트 탐색기에서 실행)
samples/sample.rvm/.att 동작 확인용 샘플 모델
```

## 빌드 및 실행 (Windows 10/11)

필요 환경
- Visual Studio 2017 **15.9** (도움말 → 정보에서 확인. 낮으면 Visual Studio Installer에서 업데이트)
- ".NET 데스크톱 개발" 워크로드
- **.NET Framework 4.7.2 Targeting Pack**
  (Visual Studio Installer → 수정 → 개별 구성 요소 → ".NET Framework 4.7.2 대상 팩")
- 인터넷 또는 사내 NuGet 미러 (처음 빌드할 때 HelixToolkit 등 패키지를 내려받음)

순서
1. `RvmViewer.sln`을 엽니다.
2. 솔루션 탐색기에서 솔루션 우클릭 → **NuGet 패키지 복원**
3. `RvmViewer.Wpf`를 우클릭 → **시작 프로젝트로 설정** → F5
4. 프로그램이 뜨면 `samples\sample.rvm`을 엽니다.

출력 위치: `src\RvmViewer.Wpf\bin\Debug\RvmViewer.exe` (x64)

## 뷰어 사용법

| 동작 | 방법 |
|---|---|
| 열기 | Ctrl+O, 메뉴, 창에 .rvm 끌어다 놓기, 명령줄 인수 |
| 속성 파일 | RVM과 같은 이름의 `.att`가 있으면 자동으로 읽음. 다른 파일은 "ATT 열기" |
| 회전 | 마우스 오른쪽 드래그 |
| 이동 (Pan) | 휠 버튼 드래그 또는 Shift + 오른쪽 드래그 |
| 확대/축소 | 휠, Ctrl + 오른쪽 드래그, 영역 확대: Ctrl + Shift + 오른쪽 드래그 |
| 회전 중심 지정 | Ctrl + 오른쪽 더블클릭 |
| 표준 뷰 | U 위, D 아래, Ctrl+F 정면, B 뒤, L 왼쪽, R 오른쪽 (보기 메뉴에도 있음) |
| 선택 | 3D 뷰 좌클릭 또는 트리 클릭 → 주황색 하이라이트 + 속성 표시 |
| 선택 보기 | F 또는 트리 더블클릭 |
| 전체 보기 / 선택 해제 | Home, Ctrl+E, 휠 더블클릭 / Esc |
| 원근 / 직교 투영 전환 | O 또는 툴바의 "직교 투영" (직교에서는 팬할 때 원근 시차로 회전하는 듯 보이는 현상이 없음) |
| 문자 인코딩 | 도구 모음에서 CP949(기본) / UTF-8 / Latin-1 선택 후 다시 열기 |
| 품질 | 곡면 분할 정밀도 (낮음/보통/높음). 대형 모델이 느리면 "낮음" |

## 사내 RVM 파일로 테스트하기

RVM 파일을 밖으로 보낼 수 없는 경우를 고려해, 문제를 **로그만으로 진단**할 수 있게 만들었습니다.

1. 먼저 `samples\sample.rvm`을 열어 뷰어 자체가 정상인지 확인합니다.
2. 실제 RVM을 엽니다. 하단 로그 창에 청크 개수, 버전, 경고, 테셀레이션 통계가 출력됩니다.
3. 문제가 있으면 **진단 → 진단 정보 복사**로 로그를 복사해 공유해 주세요.
   (형상 좌표는 포함되지 않습니다. 이름이 민감하면 해당 부분만 지워도 됩니다.)
   로그 파일 위치: `%LOCALAPPDATA%\RvmViewer\logs\`
4. 명령줄 진단 도구 (솔루션 빌드 후 `tools\RvmDump\bin\Debug\RvmDump.exe`):

```bat
RvmDump.exe D:\model\block.rvm --tree 3
RvmDump.exe D:\model\block.rvm --obj D:\temp\block.obj
RvmDump.exe --make-sample D:\temp\sample.rvm
```

   파싱 오류가 나면 오류 위치 주변 160바이트를 16진수로 출력합니다. 포맷 차이를 분석하는 데 쓸 수 있습니다.

## RVM 포맷 지원 현황

- 파일 형식 자동 판별: **바이너리(빅/리틀 엔디언)**, **텍스트(ASCII) RVM** (TRIBON 내보내기)
- 텍스트 RVM 의 PRIM 행렬은 줄 구조로 표기 방식을 판단합니다 (4개씩 3줄 → 행 우선 `[R|t]`, 3개씩 4줄 → 열 우선).
  형상 위치나 방향이 이상하면 도구 모음의 "텍스트 RVM 행렬"을 RowMajor / ColumnMajor 로 바꾼 뒤 다시 여세요.
- 청크: `HEAD`, `MODL`, `CNTB`/`CNTE`(계층), `PRIM`, `OBST`, `INSU`, `COLR`, `END:`
- 프리미티브: Pyramid, Box, RectangularTorus, CircularTorus, EllipticalDish, SphericalDish, Snout(오프셋·전단 포함), Cylinder, Sphere, FacetGroup
- 버전 차이로 청크 뒤에 모르는 필드가 있으면 다음 청크 헤더를 찾아 **재동기화**하고 경고를 남깁니다.
- 알 수 없는 청크는 건너뜁니다.

### 알려진 한계 / TODO

- FacetGroup의 구멍(다중 윤곽선) 폴리곤은 가장 큰 외곽선만 그립니다.
- Line 프리미티브는 그리지 않습니다.
- 색상은 PDMS 기본 색상표의 근사값입니다 (`ColorTable.cs`에서 사내 표준으로 교체 가능).
- 노드 보이기/숨기기, 단면(클리핑), 측정, 검색 기능은 아직 없습니다.
- 인스턴싱(동일 형상 공유)을 쓰지 않으므로 초대형 모델에서는 메모리 사용량이 큽니다.
