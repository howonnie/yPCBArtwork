# STM32 LAN I/O 보드 PCB (STM32_LAN_IO.ypcb)

ySchCAD 회로도 `ySchCAD-CSharp/samples/STM32_LAN_IO/STM32_LAN_IO.ysch` (howonnie/ySchCAD) 에서 내보낸 EDIF 로 만든 PCB 입니다.

| 파일 | 내용 |
|---|---|
| `STM32_LAN_IO.ypcb` | PCB 프로젝트 (배치·배선·GND 동박 포함) |
| `STM32_LAN_IO.edf` | 입력 EDIF 넷리스트 (ySchCAD 내보내기) |
| `STM32_LAN_IO_preview.png` | 미리보기 (빨강 TOP, 파랑 BOTTOM, 회색 비도금 구멍) |
| `generator/` | 만든 프로그램 (yPCBArtwork.Core). `dotnet run --project generator -c Release -- STM32_LAN_IO.edf out.ypcb <parts-library>/footprints/STEP2AX_V0.8_footprints.ypfl 20` |

## 결과

- 보드 140 × 100 mm, 2층, 모서리 R2, M3 고정홀 4개 (H1~H4, 비도금)
- 부품 121개 (회로도 기준), 넷 91개
- 자동배선 296/296 연결 (100%), 트랙 1947, 비아 234, BOTTOM GND 동박
- DRC 오류 0
- 설계규칙: 기본값 (신호 0.254mm, 전원 0.6mm, 클리어런스 0.2mm, 비아 0.6/0.3). 전원 넷: GND, +5V, 3.3V, AVDD, PWR_IN, PWR_F, 릴레이 접점(RLx_COM/NO/NC)

## 커넥터 배치 (고정)

| 위치 | 부품 |
|---|---|
| 아래 변 (앞면이 보드 밖을 향함) | J1 DC 5V 입력, J9 DB9(RS232), J3 RJ45(HR911105A) |
| 위 변 | J4/J5 입력 단자대, J6~J8 릴레이 출력 단자대 |
| 왼쪽 변 | J2 SWD |

나머지 부품은 자동배치(정밀 배치 20초 × 후보 4개)입니다.

## 이 보드 전용 풋프린트 (generator 안에 정의, 프로젝트 파일에 들어 있음)

- `HR911105A`, `SRD-05VDC-SL-C`, `DSUB9-F-RA`: KiCad 공식 풋프린트(RJ45_Hanrun_HR911105A_Horizontal, Relay_SPDT_SANYOU_SRD_Series_Form_C, DSUB-9_Socket_Horizontal_P2.77x2.84mm_EdgePinOffset7.70mm) 패드 좌표를 옮김
- `SO4-TLP`, `SO16-TLP`, `5EHDRC-02P`, `SMAW250-05`, `KLT-1105VE`: parts-library `STEP2AX_V0.8_footprints.ypfl`

## 제작 전에 손볼 곳

- 자동배치 결과라 이더넷 차동쌍(ETH_TXP/TXN, RXP/RXN)의 길이 맞춤, W5500 아래 아날로그 그라운드 정리, 크리스털 주변 배선은 손으로 다듬는 것이 좋습니다.
- 릴레이 접점에 AC 220V 를 걸려면 접점 넷과 저전압 회로 사이 연면거리(가능하면 슬롯)를 따로 확보해야 합니다. 지금 배치는 저전압 부하 기준입니다.
- DB9 의 앞 금속 쉘은 보드 끝 밖으로 나가는 모양입니다 (플랜지가 보드 아래 변에 오도록 배치).
