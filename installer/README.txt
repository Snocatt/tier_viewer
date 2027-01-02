Tier Player 1.0
===============

[한국어]

영상(과 만화 폴더)을 보면서 바로 등급(S/A/B/C/D)을 매기고 태그를 다는 무료 플레이어입니다.

시작하기
  1. File > Open folder 로 영상 폴더를 엽니다.
  2. 보면서 숫자키로 등급을 매깁니다: 5=S, 4=A, 3=B, 2=C, 1=D, 0=지우기
  3. 태그: t (직접 입력), s g h j (빠른 태그), u (되돌리기)   a / d: 이전 / 다음
  4. 목록에서 등급/태그 머리글을 더블클릭하면 그 그룹만 재생합니다.
  5. Shift+R: 태그로 폴더 다시 정리 (미리보기와 되돌리기 있음)
  F1 을 누르면 단축키 전체를 보고 바꿀 수 있습니다.

알아두기
  - 등급과 태그는 연 폴더의 ".tags.json" 파일에 저장됩니다. 영상 파일 자체는 바뀌지 않습니다.
  - 설정은 %APPDATA%\TierPlayer 에 저장되고, 프로그램을 지워도 남습니다.
  - 태그 검색과 AI 키는 Windows 자격 증명 관리자에 암호화되어 저장됩니다.
  - 유튜브 등 온라인 영상은 "온라인 영상 지원"(yt-dlp, Deno, ffmpeg)이 필요합니다.
    설치 때 뺐다면 처음 쓸 때 내려받을지 물어봅니다.
  - 기본 플레이어로 쓰려면: File > Preferences > General > "Set as default player"
  - 지우기: Windows 설정 > 앱 > 설치된 앱 > Tier Player > 제거

[English]

A free player for watching and rating at the same time: rate each video (or comic
folder) into a tier (S/A/B/C/D), tag it, and play only the tiers or tags you choose.

Getting started
  1. File > Open folder.
  2. Rate while watching: 5=S, 4=A, 3=B, 2=C, 1=D, 0 clears.
  3. Tags: t (type one), s g h j (quick tags), u (undo). a / d: previous / next.
  4. Double-click a tier or tag header in the list to play only that group.
  5. Shift+R rebuilds folders from tags (with a preview and undo).
  Press F1 to see and change every shortcut.

Notes
  - Ratings and tags are saved in ".tags.json" in the opened folder. Media files are never changed.
  - Settings live in %APPDATA%\TierPlayer and stay after uninstalling.
  - Keys for tag search and AI are kept encrypted in the Windows Credential Manager.
  - Online videos need "online video support" (yt-dlp, Deno, ffmpeg). If you left it out,
    the app offers to download it the first time.

License: GNU GPL v3 (LICENSE.txt). Third-party parts: THIRD-PARTY-NOTICES.txt.
Source: https://github.com/Snocatt/tier_viewer
