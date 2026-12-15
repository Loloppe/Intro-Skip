using SiraUtil.Logging;
using UnityEngine;
using UnityEngine.XR;
using Zenject;

namespace IntroSkip
{
    internal class SkipDaemon : IInitializable, ITickable
    {
        private readonly Config _config;
        private readonly SiraLog _siraLog;
        private readonly IVRPlatformHelper _vrPlatformHelper;
        private readonly ISkipDisplayService _skipDisplayService;
        private readonly AudioTimeSyncController _audioTimeSyncController;
        private readonly IReadonlyBeatmapData _readonlyBeatmapData;
        private readonly AudioTimeSyncController.InitData _initData;
        private readonly IVariableMovementDataProvider? _variableMovementDataProvider;
        private readonly Rect _headSpaceRect = new Rect(1, 1, 2, 2);

        private float _firstObjectTime = -1f;
        private float _outroSkipTime = -1f;
        private bool _skippableOutro = false;
        private bool _skippableIntro = false;
        private float _lastObjectSkipTime = -1f;
        private bool _awaitingInputRelease = true;

        private float IntroSkipTime => _firstObjectTime - Mathf.Max(2f, (_variableMovementDataProvider?.spawnAheadTime ?? 0f) + 0.5f);

        public bool CanSkip => InIntroPhase || InOutroPhase;
        public bool InIntroPhase => _skippableIntro && _audioTimeSyncController.songTime < IntroSkipTime;
        public bool InOutroPhase => _skippableOutro && _audioTimeSyncController.songTime > _lastObjectSkipTime && _audioTimeSyncController.songTime < _outroSkipTime;
        public bool SkipInputPressed => _vrPlatformHelper.GetTriggerValue(XRNode.LeftHand) >= .8f || _vrPlatformHelper.GetTriggerValue(XRNode.RightHand) >= .8f || Input.GetKey(KeyCode.I);
        public bool WantsToSkip => _audioTimeSyncController.state == IAudioTimeSource.State.Playing && !_awaitingInputRelease && SkipInputPressed;

        public SkipDaemon(Config config, SiraLog siraLog, IVRPlatformHelper vrPlatformHelper, ISkipDisplayService skipDisplayService, AudioTimeSyncController audioTimeSyncController, IReadonlyBeatmapData readonlyBeatmapData, AudioTimeSyncController.InitData initData, [InjectOptional] IVariableMovementDataProvider? variableMovementDataProvider = null)
        {
            _config = config;
            _siraLog = siraLog;
            _initData = initData;
            _vrPlatformHelper = vrPlatformHelper;
            _skipDisplayService = skipDisplayService;
            _readonlyBeatmapData = readonlyBeatmapData;
            _audioTimeSyncController = audioTimeSyncController;
            _variableMovementDataProvider = variableMovementDataProvider;
        }

        public void Initialize()
        {
            _skippableIntro = false;
            _skippableOutro = false;
            _firstObjectTime = -1;
            _outroSkipTime = -1;
            _lastObjectSkipTime = -1;
            _awaitingInputRelease = true;

            var beatmapDataItems = _readonlyBeatmapData.allBeatmapDataItems;
            float firstObjectTime = _initData.audioClip.length;
            float lastObjectTime = -1f;

            int objectCount = 0;

            foreach (var item in beatmapDataItems)
            {
                float endTime;
                if (item is NoteData)
                    endTime = item.time;
                else if (item is ObstacleData obstacle && IsObstacleInHeadArea(obstacle))
                    endTime = item.time + obstacle.duration;
                else if (item is SliderData slider && slider.sliderType == SliderData.Type.Burst)
                    endTime = slider.tailTime;
                else
                    continue;

                objectCount++;
                if (item.time < firstObjectTime)
                    firstObjectTime = item.time;
                if (endTime > lastObjectTime)
                    lastObjectTime = endTime;
            }

            if (objectCount == 0)
                return;

            if (firstObjectTime > 5f)
            {
                _skippableIntro = _config.AllowIntroSkip;
                _firstObjectTime = firstObjectTime;
            }
            if ((_initData.audioClip.length - lastObjectTime) >= 5f)
            {
                _skippableOutro = _config.AllowOutroSkip;
                _outroSkipTime = _initData.audioClip.length - 1.5f;
                _lastObjectSkipTime = lastObjectTime + 0.5f;
            }
            _siraLog.Debug($"Skippable Intro: {_skippableIntro} | Skippable Outro: {_skippableOutro}");
            _siraLog.Debug($"First Object Time: {firstObjectTime} | Last Object Time: {lastObjectTime}");
            _siraLog.Debug($"Outro Skip Time: {_outroSkipTime}");
        }

        public void Tick()
        {
            if (!CanSkip || _audioTimeSyncController.state != IAudioTimeSource.State.Playing)
                _awaitingInputRelease = true;
            else if (!SkipInputPressed)
                _awaitingInputRelease = false;

            if (CanSkip)
            {
                if (!_skipDisplayService.Active)
                    _skipDisplayService.Show();

                if (WantsToSkip)
                {
                    _vrPlatformHelper.TriggerHapticPulse(XRNode.LeftHand, 0.1f, 0.2f, 1);
                    _vrPlatformHelper.TriggerHapticPulse(XRNode.RightHand, 0.1f, 0.2f, 1);
                    _awaitingInputRelease = true;
                    if (InIntroPhase)
                    {
                        SeekToSongTime(IntroSkipTime);
                        _skippableIntro = false;
                    }
                    else if (InOutroPhase)
                    {
                        SeekToSongTime(_outroSkipTime);
                        _skippableOutro = false;
                    }
                }
            }
            else if (_skipDisplayService.Active && !CanSkip)
            {
                _skipDisplayService.Hide();
                return;
            }
        }

        private void SeekToSongTime(float songTime)
        {
            _audioTimeSyncController.SeekTo((songTime - _audioTimeSyncController.startSongTime) / _audioTimeSyncController.timeScale);
        }

        private bool IsObstacleInHeadArea(ObstacleData data)
        {
            var dataRect = new Rect(data.lineIndex, (int)data.lineLayer, data.width, data.height);
            return _headSpaceRect.Overlaps(dataRect);
        }
    }
}