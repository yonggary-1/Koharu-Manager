[English](README.md) | 한국어

# Koharu Manager

Koharu Manager는 만화 번역 앱 [Koharu](https://github.com/koharu-rs/koharu)와 함께 쓰는 프로그램입니다. Koharu로 만드는 한국어 번역본의 번역과 식자를 더 좋게 하려고 만들었습니다. 로컬 모델 3개까지로 번역해 말풍선마다 가장 나은 번역을 고르게 하고, 글자 크기·줄바꿈·쓰기 방향을 직접 계산합니다. 그래서 일본어 세로쓰기에 맞춘 좁고 긴 말풍선에서도 한국어 글자가 알아보기 힘들 만큼 작아지지 않습니다.

두 프로그램을 바탕으로 합니다. 그림을 다루는 일은 Koharu가 하고, 식자 방식은 [당근망가번역기(CarrotMangaTranslator)](https://github.com/ucx0204/CarrotMangaTranslator)에서 가져왔습니다. 자세한 내용은 [Koharu와 당근망가번역기를 쓰는 방식](#koharu와-당근망가번역기를-쓰는-방식)에 있습니다.

화면은 한국어이고, 번역 지시문은 일본어 → 한국어 번역에 맞춰져 있습니다.

## 기능

- **모델 3개까지 비교**: 글자 블록마다 후보를 나란히 보여 줍니다. 하나를 고르거나 직접 씁니다. 모든 모델의 번역이 같은 블록은 한 칸으로 줄여 보여 줍니다.
- **일괄 번역**: 글자 찾기, OCR, 글자 지우기, 번역을 차례로 합니다.
- **Koharu 밖에서 계산하는 식자**: 글자를 줄이기 전에 낱말을 끊고, 한 쪽의 대사 크기를 비슷하게 맞춥니다. 넓은 말풍선은 채웁니다. 원문이 세로로 긴 블록은 세로쓰기로 놓았을 때 줄넘김이 줄거나 글자가 커지면 세로쓰기로 바꾸고, 감탄사나 비명은 늘 세로로 씁니다. 블록마다 손으로 바꿀 수도 있습니다.
- **글꼴 맞추기**: 원문 글자와 닮은 설치 글꼴을 고릅니다. FontDNA 모델(선택) 또는 설치된 당근망가번역기(CarrotMangaTranslator)의 글꼴 판단기를 씁니다.
- **장평·자간**: 원문 글자에서 재서 맞춥니다.
- **작품마다 용어집과 메모**, 이름 표기 맞추기, 효과음 빼기, 찾기·바꾸기.
- **놓친 글자 찾기**: 감지 임곗값을 바꿔 쪽을 다시 스캔하거나, Koharu가 놓친 글자를 상자로 감싸 넣습니다.
- **내보내기**: JPG 파일, 폴더, ZIP 파일.

## Koharu와 당근망가번역기를 쓰는 방식

| | Koharu | 당근망가번역기 |
|---|---|---|
| 필요한가 | 꼭 필요합니다. 프로젝트를 연 채로 켜 두어야 합니다. | 없어도 됩니다. 글꼴 판단기를 쓸 때만 설치합니다. |
| 맡는 일 | 글자 찾기, OCR, 글자 지우기, 완성된 쪽 그리기와 내보내기 | 식자 방식의 바탕, 글꼴 고르기(선택) |
| 쓰는 방법 | Koharu의 로컬 MCP 서버로 시키고, 결과를 열려 있는 Koharu 프로젝트에 써 넣습니다. 다시 스캔은 Koharu 창도 조작합니다. | 식자 방식은 C#으로 옮겨 이 프로그램에 넣었습니다. 글꼴 판단기와 글꼴은 사용자가 설치한 당근망가번역기에서 읽습니다. |

**Koharu Manager가 직접 하는 일**은 `llama-server`로 번역 모델을 돌리고, 후보와 고른 번역을 보관하고, 글자 크기·줄바꿈·쓰기 방향·장평·자간을 계산하는 것입니다.

### 당근망가번역기에서 가져온 기능

| 당근망가번역기의 기능 | 여기서 쓰는 방식 | 보이는 곳 |
|---|---|---|
| 줄 나누기: 낱말이 덜 끊기는 안을 먼저 고르고, 한 글자 줄을 피하고, 줄 길이를 고르게 함 | C#으로 옮겨 고침 | Koharu를 뺀 모든 **식자** 설정 |
| 말풍선 모양을 따라가는 줄 폭 계산 | 옮겨 고침 | 위와 같음 |
| 글자 크기 찾기: 들어가는 가장 큰 크기를 찾고, 낱말을 끊지 않으려고 80%까지 줄여 봄 | 옮겨 고침 | 당근 100%, 당근 80%, 추천 설정의 출발점 |
| 한 쪽의 대사 크기 맞추기 | 단순하게 줄여 옮김 | 당근 100%, 당근 80% |
| 글꼴 판단기(`font-editorial`): 블록마다 글꼴과 굵기를 고르는 AI 모델 | 들어 있지 않음. 사용자가 설치한 당근망가번역기의 것을 별도 프로그램으로 띄움 | **글꼴** 칸의 당근 판단 |
| 한국어 글꼴 21종 | 들어 있지 않음. 이름 목록만 있고, 파일은 사용자가 설치한 당근망가번역기에서 읽음 | 설정(⚙)의 당근 글꼴. Windows 사용자 계정에 설치할 수 있음 |

추천 설정의 쪽 크기 맞춤, 넓은 말풍선 채우기, 자동 세로쓰기와 장평·자간 맞추기는 당근망가번역기에서 가져온 것이 아닙니다. 당근망가번역기의 글자 찾기, OCR, 글자 지우기, 번역, 화면은 쓰지 않습니다.

글꼴 판단기를 쓰려면 글꼴 모델까지 받아 둔 당근망가번역기가 설치돼 있어야 합니다. 그 폴더는 읽기만 하고 바꾸지 않습니다.

## 실행 환경

- Windows 10 또는 11, 64비트(Windows 11에서 만들고 시험함)
- [Koharu](https://github.com/koharu-rs/koharu)(0.127.3에서 시험함)
- [.NET 8 데스크톱 런타임](https://dotnet.microsoft.com/download/dotnet/8.0)(x64)
- Microsoft Edge WebView2 런타임(Windows 11에는 들어 있음)
- [llama.cpp](https://github.com/ggml-org/llama.cpp/releases)의 `llama-server.exe`
- 선택: [당근망가번역기](https://github.com/ucx0204/CarrotMangaTranslator). 글꼴 판단기를 쓸 때만 필요합니다.
- GGUF 형식 번역 모델 하나 이상과, 그 모델이 들어갈 만한 메모리를 가진 GPU. Koharu, LM Studio, Ollama, Lemonade로 받은 모델은 자동으로 찾습니다.
- 다시 스캔을 쓰려면 Windows의 한국어 글자 인식 기능이 있고 Koharu 화면이 한국어여야 합니다.

## 설치

1. 릴리즈에서 `Koharu-Manager-win-x64.zip`을 받아 Koharu 폴더(`koharu.exe`가 있는 폴더)에 풉니다.
2. **처음 켜기 전에** `Koharu-Manager\settings.json`을 열어 `llama-server.exe` 경로를 적습니다. 역슬래시는 두 번씩 씁니다.

   ```json
   "llamaServer": "C:\\llama.cpp\\llama-server.exe",
   ```

   이 파일은 `Koharu-Manager.data`를 만들 때 한 번만 읽습니다. 나중에 경로를 바꾸려면 프로그램을 끄고 `Koharu-Manager.data` 안의 `settings.json`을 고칩니다. `Koharu-Manager.data`는 보통 ZIP 파일입니다.
3. 선택: FontDNA로 글꼴을 맞추려면 [ClosedBrain/FontDNA-V2](https://huggingface.co/ClosedBrain/FontDNA-V2)에서 ONNX 모델을 받아 `Koharu-Manager-models\glyphdna.onnx`로 저장합니다.

### 글꼴

글꼴은 들어 있지 않습니다. 기본 글꼴 묶음은 THE명품명조2B(`CREMA_MYUNGJO2B.ttf`)와 서울남산 장체(`SeoulNamsanB.ttf`)를 쓰며, `C:\Windows\Fonts`에 모든 사용자용으로 설치돼 있어야 합니다. 없으면 **글꼴** 칸에서 다른 묶음을 고르거나, **식자** 칸에서 **Koharu**를 골라 식자를 Koharu에 맡깁니다.

## 사용 방법

1. Koharu를 켜고 프로젝트를 엽니다.
2. `Koharu-Manager.exe`를 켜고 설정(⚙)에서 번역 모델을 3개까지 고릅니다.
3. **Koharu 읽기**를 누릅니다.
4. **일괄 번역**을 누릅니다. 글자 블록이 없으면 글자 찾기와 OCR부터 합니다.
5. 블록마다 번역을 고르거나 직접 고칩니다.
6. **반영**을 누르면 Koharu 프로젝트에 써 넣고, **JPG 내보내기**를 누르면 반영한 뒤 내보냅니다.

그 뒤에는 Koharu의 [실행]을 누르지 마세요. 블록이 새로 만들어져 Koharu Manager의 블록과 맞지 않게 됩니다.

설정과 작업은 모두 프로그램 옆 `Koharu-Manager.data` 파일 하나에 저장됩니다. 예전 이름인 KoharuPick으로 쓰던 `KoharuPick.data`가 있으면 처음 켤 때 복사해 이어 쓰고, 원래 파일은 그대로 둡니다.

## 소스에서 빌드하기

.NET 8 SDK를 설치하고 PowerShell에서 실행합니다.

```powershell
.\publish.ps1
```

묶음은 `out\Koharu-Manager-win-x64.zip`에 만들어집니다. `.\publish.ps1 -KoharuDir <폴더>`로 하면 Koharu 폴더에 설치까지 합니다.

## 라이선스

Copyright (C) 2026 yonggary-1

Koharu Manager는 자유 소프트웨어입니다. [GNU 일반 공중 사용 허가서(GPL) 버전 3](LICENSE)의 조건에 따라 다시 배포하거나 고칠 수 있습니다(GPL-3.0-only). 쓸모 있기를 바라며 배포하지만, 상품성이나 특정 목적에 맞는다는 묵시적 보증을 포함해 어떤 보증도 하지 않습니다.

식자 계산은 [당근망가번역기(CarrotMangaTranslator)](https://github.com/ucx0204/CarrotMangaTranslator) 3.11.1(GPL-3.0-only)의 방식을 옮긴 것이며, 2026년 12월 15일부터 고쳐 왔습니다. 이것과 그 밖의 다른 저작물은 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)에 적었습니다.

Koharu Manager는 독립된 프로젝트이며 Koharu, 당근망가번역기와 제휴 관계가 없습니다. 번역할 권리가 있는 작품에만 쓰세요.
