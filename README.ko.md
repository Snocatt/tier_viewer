<p align="center"><img src="assets/brand/logo_wide.png" alt="Tier Player" width="420"></p>

<p align="center"><b>보면서 바로 티어를 매기세요.</b><br>
영상과 만화를 보면서 등급을 나누는 무료 Windows 플레이어입니다.</p>

<p align="center"><a href="https://github.com/Snocatt/tier_viewer/releases"><b>다운로드</b></a> · <a href="README.md">English</a></p>

![Tier Player: 왼쪽은 영상, 오른쪽은 티어별 목록](docs/images/player-ko.jpg)

## 무엇을 하나요

- **키 하나로 평가합니다.** 재생 중에 `5`를 누르면 S, `4`는 A, `1`은 D입니다. 티어 이름과 색을 바꾸고 더 추가할 수도 있습니다.
- **보고 싶은 것만 재생합니다.** 티어나 태그를 두 번 클릭하면 다음, 무작위, 자동 재생이 그 안에서만 움직입니다.
- **보면서 태그를 답니다.** `T`를 누르고 쓰거나, 빠른 태그 키를 쓰거나, 온라인에서 찾습니다 (영화, TV, 애니, 만화).
- **만화와 그림도 봅니다.** 이미지 폴더와 `.cbz`, `.cbr`, `.cb7`, `.zip`, `.rar`, `.7z` 파일을 열고, 두 쪽 보기, 세로 스크롤, 오른쪽에서 왼쪽 읽기를 지원합니다.
- **토너먼트로 겨룹니다.** 두 영상을 나란히 틀고 더 좋은 쪽을 고릅니다.
- **온라인 영상도 됩니다.** 유튜브 같은 사이트의 주소를 붙여넣으면 파일처럼 평가할 수 있습니다.
- **파일은 그대로 둡니다.** 평가와 태그는 영상이나 그림 파일을 바꾸거나 옮기지 않습니다.

한국어와 영어를 지원합니다. 계정, 광고, 사용 기록 수집이 없습니다.

## 설치

1. [Releases](https://github.com/Snocatt/tier_viewer/releases)에서 가장 최근의 `TierPlayer-…-Setup.exe`를 받습니다.
2. 실행합니다. 설치 파일에 유료 서명 인증서가 없어서 "Windows의 PC 보호" 창이 뜰 수 있습니다. 이 페이지에서 받은 파일이 맞는지 확인한 뒤 **추가 정보 → 실행**을 누르세요.
3. **Tier Player**를 켜고 `Ctrl`+`O`로 폴더를 엽니다.

64비트 Windows 10 또는 11과 디스크 여유 공간 약 1GB가 필요합니다. 관리자 권한이나 다른 프로그램은 필요 없습니다. 릴리스마다 설치 파일의 SHA-256 값을 적어 둡니다.

## 먼저 알아둘 키

| 키 | 기능 |
|---|---|
| `5` `4` `3` `2` `1` `0` | S, A, B, C, D, 지우기 |
| `A` / `D` | 이전 / 다음 |
| `Space` | 재생, 일시정지 |
| `T` | 태그 추가 |
| `U` | 되돌리기 |
| `R` | 무작위 |
| `/` | 검색 |
| `Tab` | 명령 찾기 |
| `F1` | 모든 단축키 보기와 바꾸기 |

자세한 설명서는 앱의 **도움말** 메뉴에 있습니다.

## 데이터와 인터넷

- 평가와 태그는 연 폴더 안의 작은 숨김 파일 `.tags.json`에 저장됩니다. 설정, 기록, 매일 백업은 `%APPDATA%\TierPlayer`에 있습니다. 프로그램을 제거해도 둘 다 남습니다.
- 태그 검색이나 AI에 넣은 키는 Windows 자격 증명 관리자에 암호화되어 저장됩니다.
- 앱은 직접 쓰는 기능에만 인터넷을 씁니다: 온라인 영상, 온라인 태그 검색, 직접 설정한 AI (기본은 꺼짐). 온라인 영상 지원을 설치했다면 도우미 프로그램 yt-dlp가 하루에 한 번쯤 GitHub에서 자기 업데이트를 확인합니다.

## 문제와 제안

[의견 양식](https://docs.google.com/forms/d/e/1FAIpQLSf5OKcFi5wzN3RxXZJV4T-GDUMI5Ltz04uHzz1lpvLv0edpzQ/viewform)(계정 필요 없음, 개발자만 봄)이나 GitHub [이슈](https://github.com/Snocatt/tier_viewer/issues/new/choose)(누구나 볼 수 있음)에 적어 주세요. 버그라면 무엇을 하던 중이었는지도 알려 주세요. 오류 창이 떴다면 `%APPDATA%\TierPlayer\crash.log`가 도움이 됩니다. 파일 이름이 들어 있을 수 있으니 올리기 전에 한번 읽어 보세요.

## 라이선스

[GNU GPL v3](LICENSE.txt) 자유 소프트웨어입니다. 함께 들어 있는 프로그램은 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)에 있습니다. 직접 빌드하는 방법은 [영어 README](README.md#build-it-yourself)에 있습니다.

This product uses the TMDB API but is not endorsed or certified by TMDB.
