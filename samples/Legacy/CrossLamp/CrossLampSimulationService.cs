using Microsoft.Extensions.Logging;

namespace CrossLamp
{

    /// <summary>
    /// CrossLamp 交通灯模拟服务
    /// Modbus 布局: 线圈0-5 = 六个灯, 线圈6 = Start, 保持寄存器7 = Mode
    /// 主灯循环(25秒): 绿灯17秒 -> 闪烁3秒(剩8秒) -> 黄灯3秒(剩5秒) -> 红灯2秒(全红)
    /// 辅灯循环(20秒): 绿灯12秒 -> 闪烁3秒(剩8秒) -> 黄灯3秒(剩5秒) -> 红灯2秒(全红)
    /// 总周期: 45秒
    /// </summary>
    public class CrossLampSimulationService
    {
        private const int TotalCycleSeconds = 45;
        private const int MainGreenSeconds = 25;
        private const int MainSteadyGreenEnd = 17;
        private const int MainBlinkEnd = 20;
        private const int MainYellowEnd = 23;
        private const int SubGreenStart = 25;
        private const int SubSteadyGreenEnd = 37;
        private const int SubBlinkEnd = 40;
        private const int SubYellowEnd = 43;

        private const byte ModeStopped = 0;
        private const byte ModeRunning = 1;
        private const byte ModeYellowFlash = 2;
        private const byte ModeRedFlash = 3;

        private readonly CrossLampDataStore _dataStore;
        private readonly ILogger<CrossLampSimulationService> _logger;

        public CrossLampSimulationService(
            CrossLampDataStore dataStore,
            ILogger<CrossLampSimulationService> logger)
        {
            _dataStore = dataStore;
            _logger = logger;
        }

        public void ExecuteScanCycle(int scanCycle)
        {
            lock (_dataStore.Lock)
            {
                byte mode = (byte)_dataStore.ReadHoldingRegisters(7, 1)[0];

                if (mode == ModeStopped)
                {
                    SetLamps(false, false, false, false, false, false);
                    return;
                }

                if (mode == ModeYellowFlash)
                {
                    bool flashOn = (scanCycle % 10) < 5;
                    SetLamps(false, flashOn, false, false, flashOn, false);
                    return;
                }

                if (mode == ModeRedFlash)
                {
                    bool flashOn = (scanCycle % 10) < 5;
                    SetLamps(flashOn, false, false, flashOn, false, false);
                    return;
                }

                bool start = _dataStore.ReadCoils(6, 1)[0];
                if (!start)
                {
                    return;
                }

                int totalSeconds = (scanCycle / 10) % TotalCycleSeconds;
                bool blinkOn = (scanCycle % 10) < 5;

                bool mainRed = false, mainYellow = false, mainGreen = false;
                bool subRed = false, subYellow = false, subGreen = false;

                if (totalSeconds < MainSteadyGreenEnd)
                {
                    mainGreen = true;
                    subRed = true;
                }
                else if (totalSeconds < MainBlinkEnd)
                {
                    mainGreen = blinkOn;
                    subRed = true;
                }
                else if (totalSeconds < MainYellowEnd)
                {
                    mainYellow = true;
                    subRed = true;
                }
                else if (totalSeconds < MainGreenSeconds)
                {
                    mainRed = true;
                    subRed = true;
                }
                else if (totalSeconds < SubSteadyGreenEnd)
                {
                    mainRed = true;
                    subGreen = true;
                }
                else if (totalSeconds < SubBlinkEnd)
                {
                    mainRed = true;
                    subGreen = blinkOn;
                }
                else if (totalSeconds < SubYellowEnd)
                {
                    mainRed = true;
                    subYellow = true;
                }
                else
                {
                    mainRed = true;
                    subRed = true;
                }

                SetLamps(mainRed, mainYellow, mainGreen, subRed, subYellow, subGreen);
            }
        }

        private void SetLamps(bool mainRed, bool mainYellow, bool mainGreen,
            bool subRed, bool subYellow, bool subGreen)
        {
            _dataStore.WriteCoil(0, mainRed);
            _dataStore.WriteCoil(1, mainYellow);
            _dataStore.WriteCoil(2, mainGreen);
            _dataStore.WriteCoil(3, subRed);
            _dataStore.WriteCoil(4, subYellow);
            _dataStore.WriteCoil(5, subGreen);
        }
    }
}
