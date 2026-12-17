# STM32 USB I/O 보드 PCB (STM32_USB_IO.ypcb)

ySchCAD 회로도 `ySchCAD-CSharp/samples/STM32_USB_IO/STM32_USB_IO.ysch` (howonnie/ySchCAD) 에서 내보낸 EDIF 로 만든 PCB 입니다.

> rev 0.2 (2026-12-17): LAN(W5500 + RJ45) 대신 USB Type-C 로 바꾼 판. 이전 LAN 판은 git 기록(`examples/STM32_LAN_IO`)에 있습니다.

| 파일 | 내용 |
|---|---|
| `STM32_USB_IO.ypcb` | PCB 프로젝트 (배치·배선·GND 동박 포함) |
| `STM32_USB_IO.edf` | 입력 EDIF 넷리스트 (ySchCAD 내보내기) |
| `STM32_USB_IO_preview.png` | 미리보기 (빨강 TOP, 파랑 BOTTOM, 회색 비도금 구멍) |
| `generator/` | 만든 프로그램 (yPCBArtwork.Core). `dotnet run --project generator -c Release -- STM32_USB_IO.edf out.ypcb <parts-library>/footprints/STEP2AX_V0.8_footprints.ypfl 20` |

## 결과

- 보드 140 × 100 mm, 2층, 모서리 R2, M3 고정홀 4개 (H1~H4, 비도금)
- 부품 98개 + 고정홀 4개, 넷 74개
- 자동배선 231/231 연결 (100%), 트랙 1679, 비아 216, BOTTOM GND 동박
- DRC 오류 0
- 설계규칙: 신호 0.254mm, 전원 0.6mm, 클리어런스 0.2mm, 비아 0.6/0.3. USB-C 0.5mm 피치 패드 때문에 배선 그리드 0.127mm.
  전원 넷: GND, +5V, 3.3V, USB_VBUS, PWR_IN, PWR_F, 릴레이 접점(RLx_COM/NO/NC)

## 커넥터 배치 (고정)

| 위치 | 부품 |
|---|---|
| 아래 변 (앞면이 보드 밖을 향함) | J1 DC 5V 입력, J9 DB9(RS232), J3 USB-C (옆에 U3 ESD, D3 VBUS 다이오드 고정) |
| 위 변 | J4/J5 입력 단자대, J6~J8 릴레이 출력 단자대 |
| 왼쪽 변 | J2 SWD |

나머지 부품은 자동배치(정밀 배치 20초 × 후보 4개)입니다.

## 이 보드 전용 풋프린트 (generator 안에 정의, 프로젝트 파일에 들어 있음)

- `USBC_16P` (TYPE-C-31-M-12): KiCad `USB_C_Receptacle_HRO_TYPE-C-31-M-12` 패드 좌표. 16핀 제품이라 GND/VBUS 패드는 A·B 공용(A1=B12, A4=B9, A9=B4, A12=B1). 실드 다리 4개는 타원 패드 → 슬롯 구멍 0.6×1.7 / 0.6×1.2 로 거버에 나감. 위치 핀 2개 Ø0.65 비도금
- `SRD-05VDC-SL-C`, `DSUB9-F-RA`: KiCad 공식 풋프린트 패드 좌표를 옮김
- `SO4-TLP`, `SO16-TLP`, `5EHDRC-02P`, `SMAW250-05`, `KLT-1105VE`: parts-library `STEP2AX_V0.8_footprints.ypfl`

## 제작 전에 손볼 곳

- USB D+/D- (USB_DP/USB_DM) 는 자동배선이라 차동쌍 길이·간격이 맞춰져 있지 않습니다. Full-Speed(12Mbps)라 크게 민감하진 않지만 J3 → U3 → U2 를 짧고 나란히 다듬는 것이 좋습니다.
- USB-C 리셉터클 앞면은 보드 끝에서 약 0.9mm 안쪽입니다. 케이스 구멍에 맞춰 J3 의 Y 위치를 조정하세요.
- 릴레이 접점에 AC 220V 를 걸려면 접점 넷과 저전압 회로 사이 연면거리(가능하면 슬롯)를 따로 확보해야 합니다. 지금 배치는 저전압 부하 기준입니다.
- DB9 의 앞 금속 쉘은 보드 끝 밖으로 나가는 모양입니다 (플랜지가 보드 아래 변에 오도록 배치).
