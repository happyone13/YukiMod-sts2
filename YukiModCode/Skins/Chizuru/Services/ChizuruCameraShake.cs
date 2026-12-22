using Godot;

namespace chizuruCharacter.chizuruCharacterCode.Services;

public static class ChizuruCameraShake
{
    private static Tween? _activeCm1Tween;
    private static Tween? _activeCm2Tween;
    private static Tween? _activeTargetTween;
    private static Tween? _activeCamZoomTween;

    private static Vector2 _originalPosition;
    private static CancellationTokenSource? _cm1Cts;
    private static CancellationTokenSource? _cm2Cts;
    private static CancellationTokenSource? _targetCts;
    private static CancellationTokenSource? _camZoomCts;

    private static async Task WaitForTweenAsync(Node owner, Tween? tween, CancellationToken token, int timeoutMs)
    {
        if (tween == null || !GodotObject.IsInstanceValid(owner) || !tween.IsValid() || token.IsCancellationRequested)
            return;

        async Task AwaitSignalAsync()
        {
            await owner.ToSignal(tween, Tween.SignalName.Finished);
        }

        var signalTask = AwaitSignalAsync();
        var guardTask = Task.Delay(timeoutMs, token);
        var completed = await Task.WhenAny(signalTask, guardTask);
        if (completed != signalTask)
        {
            if (tween.IsValid())
                tween.Kill();
            token.ThrowIfCancellationRequested();
        }
    }

    #region PlayCamZoomInAsync

    public static async Task PlayCamZoomInAsync(
        Camera2D camera,
        Vector2 fromPosition,
        Vector2 targetGlobalPosition,
        Vector2 targetZoom,
        float duration)
    {
        if (camera == null || !GodotObject.IsInstanceValid(camera)) return;

        StopCamZoom();
        _camZoomCts = new CancellationTokenSource();
        var token = _camZoomCts.Token;

        try
        {
            camera.Position = fromPosition;
            camera.Zoom = Vector2.One;

            _activeCamZoomTween = camera.CreateTween();
            _activeCamZoomTween.SetParallel(true);

            _activeCamZoomTween.TweenProperty(camera, "position", targetGlobalPosition, duration)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);

            _activeCamZoomTween.TweenProperty(camera, "zoom", targetZoom, duration)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);

            if (_activeCamZoomTween != null && _activeCamZoomTween.IsValid())
            {
                await WaitForTweenAsync(camera, _activeCamZoomTween, token, Math.Max(1500, (int)(duration * 1000f) + 1000));
            }

            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruCameraShake] CamZoomIn error: {ex.Message}");
        }
    }

    #endregion

    #region PlayCamZoomOutAsync

    public static async Task PlayCamZoomOutAsync(
        Camera2D camera,
        Vector2 originalGlobalPosition,
        float duration)
    {
        if (camera == null || !GodotObject.IsInstanceValid(camera))
        {
            GD.PrintErr("[ChizuruCameraShake] CamZoomOut: camera is null or invalid!");
            return;
        }

        StopCamZoom();
        _camZoomCts = new CancellationTokenSource();
        var token = _camZoomCts.Token;

        try
        {
            _activeCamZoomTween = camera.CreateTween();
            _activeCamZoomTween.SetParallel(true);

            _activeCamZoomTween.TweenProperty(camera, "position", originalGlobalPosition, duration)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.InOut);

            _activeCamZoomTween.TweenProperty(camera, "zoom", Vector2.One, duration)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.InOut);

            if (_activeCamZoomTween != null && _activeCamZoomTween.IsValid())
            {
                await WaitForTweenAsync(camera, _activeCamZoomTween, token, Math.Max(1500, (int)(duration * 1000f) + 1000));
            }
            else
            {
                GD.PrintErr("[ChizuruCameraShake] CamZoomOut: tween is null or invalid after creation!");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruCameraShake] CamZoomOut error: {ex.Message}");
        }
    }

    #endregion

    #region PlayCameraShakeCm1Async

    public static async Task PlayCameraShakeCm1Async(Control shakeTarget)
    {
        if (shakeTarget == null || !GodotObject.IsInstanceValid(shakeTarget)) return;

        StopCm1();
        _cm1Cts = new CancellationTokenSource();
        var token = _cm1Cts.Token;
        _originalPosition = shakeTarget.Position;

        try
        {
            _activeCm1Tween = shakeTarget.CreateTween();

            var keyframes = new (float time, float y)[]
            {
                (0.000f, 0f),
                (0.300f, 40f),
                (0.333f, -30f),
                (0.367f, 10f),
                (0.400f, -10f),
                (0.433f, 8f),
                (0.467f, -8f),
                (0.500f, 6f),
                (0.533f, -6f),
                (0.567f, 4f),
                (0.600f, -4f),
                (0.633f, 2f),
                (0.667f, -2f),
                (0.700f, 0f),
                (1.167f, 0f),
                (1.200f, 10f),
                (1.233f, -6f),
                (1.267f, 4f),
                (1.300f, -8f),
                (1.333f, 15f),
                (1.367f, -10f),
                (1.400f, 8f),
                (1.433f, -6f),
                (1.467f, 15f),
                (1.500f, -6f),
                (1.533f, 4f),
                (1.567f, -2f),
                (1.600f, 6f),
                (1.633f, 20f),
                (1.667f, -30f),
                (1.700f, 0f),
                (1.967f, 40f),
                (2.000f, -20f),
                (2.033f, 20f),
                (2.067f, -15f),
                (2.100f, 15f),
                (2.133f, -12f),
                (2.167f, 12f),
                (2.200f, -10f),
                (2.233f, 10f),
                (2.267f, -16f),
                (2.300f, 16f),
                (2.333f, -14f),
                (2.367f, 14f),
                (2.400f, -12f),
                (2.433f, 10f),
                (2.467f, -10f),
                (2.500f, 0f),
            };

            for (int i = 1; i < keyframes.Length; i++)
            {
                if (token.IsCancellationRequested) return;

                var prevTime = keyframes[i - 1].time;
                var curTime = keyframes[i].time;
                var duration = curTime - prevTime;
                var delay = prevTime;

                _activeCm1Tween.TweenProperty(shakeTarget, "position:y", _originalPosition.Y + keyframes[i].y, duration)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.InOut)
                    .SetDelay(delay);
            }

            if (_activeCm1Tween != null && _activeCm1Tween.IsValid())
            {
                await WaitForTweenAsync(shakeTarget, _activeCm1Tween, token, 4000);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruCameraShake] Cm1 error: {ex.Message}");
        }
        finally
        {
            if (shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                shakeTarget.Position = new Vector2(shakeTarget.Position.X, _originalPosition.Y);
            }
            _activeCm1Tween = null;
        }
    }

    #endregion

    #region PlayCameraShakeCm2Async

    public static async Task PlayCameraShakeCm2Async(Control shakeTarget)
    {
        if (shakeTarget == null || !GodotObject.IsInstanceValid(shakeTarget)) return;

        StopCm2();
        _cm2Cts = new CancellationTokenSource();
        var token = _cm2Cts.Token;

        var originalPos = shakeTarget.Position;
        var originalRotation = shakeTarget.Rotation;

        try
        {
            _activeCm2Tween = shakeTarget.CreateTween();

            var keyframes = new (float time, float x, float y)[]
            {
                (0.000f, 0f,    40f),
                (0.033f, 0f,   -40f),
                (0.067f, 0.06f, 20f),
                (0.100f, 0.02f,-20f),
                (0.133f, 0.06f, 18f),
                (0.167f, 0.02f,-18f),
                (0.200f, 0.06f, 16f),
                (0.233f, 0.03f,-16f),
                (0.267f, 0.06f, 14f),
                (0.300f, 0.03f,-14f),
                (0.333f, 0.05f, 12f),
                (0.367f, 0.03f,-12f),
                (0.400f, 0.05f, 10f),
                (0.433f, 0.03f,-10f),
                (0.467f, 0.05f,  8f),
                (0.500f, 0.03f, -8f),
                (0.533f, 0.05f,  6f),
                (0.567f, 0.04f, -6f),
                (0.600f, 0.05f,  4f),
                (0.633f, 0.04f, -4f),
                (0.667f, 0.04f,  2f),
                (0.700f, 0.04f, -2f),
                (0.733f, 0.04f,  0f),
            };

            for (int i = 1; i < keyframes.Length; i++)
            {
                if (token.IsCancellationRequested) return;

                var prevTime = keyframes[i - 1].time;
                var curTime = keyframes[i].time;
                var duration = curTime - prevTime;
                var delay = prevTime;

                _activeCm2Tween.TweenProperty(shakeTarget, "position:y", originalPos.Y + keyframes[i].y, duration)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.InOut)
                    .SetDelay(delay);

                _activeCm2Tween.TweenProperty(shakeTarget, "position:x", originalPos.X + keyframes[i].x, duration)
                    .SetTrans(Tween.TransitionType.Sine)
                    .SetEase(Tween.EaseType.InOut)
                    .SetDelay(delay);
            }

            shakeTarget.Rotation = originalRotation + Mathf.DegToRad(-0.06f);

            if (_activeCm2Tween != null && _activeCm2Tween.IsValid())
            {
                await WaitForTweenAsync(shakeTarget, _activeCm2Tween, token, 2000);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruCameraShake] Cm2 error: {ex.Message}");
        }
        finally
        {
            if (shakeTarget != null && GodotObject.IsInstanceValid(shakeTarget))
            {
                shakeTarget.Position = originalPos;
                shakeTarget.Rotation = originalRotation;
            }
            _activeCm2Tween = null;
        }
    }

    #endregion

    #region PlayTargetNodeAnimationAsync

    public static async Task PlayTargetNodeAnimationAsync(Node2D targetNode, Vector2 targetPosition)
    {
        if (targetNode == null || !GodotObject.IsInstanceValid(targetNode)) return;

        StopTarget();
        _targetCts = new CancellationTokenSource();
        var token = _targetCts.Token;

        try
        {
            targetNode.GlobalPosition = targetPosition;
            targetNode.Scale = Vector2.One;
            targetNode.Rotation = 0f;

            var flyOffset = new Vector2(-1966.77f, 652.46f);
            var snapOffset = new Vector2(-76.37f, 25.33f);

            if (token.IsCancellationRequested) return;
            _activeTargetTween = targetNode.CreateTween();
            _activeTargetTween.SetParallel(true);

            _activeTargetTween.TweenProperty(targetNode, "global_position", targetPosition + flyOffset, 0.267f)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);

            _activeTargetTween.TweenProperty(targetNode, "scale", new Vector2(5.71f, 5.71f), 0.267f)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);

            _activeTargetTween.Parallel().TweenProperty(targetNode, "rotation", Mathf.DegToRad(7.53f), 0.267f)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);

            if (_activeTargetTween != null && _activeTargetTween.IsValid())
            {
                await WaitForTweenAsync(targetNode, _activeTargetTween, token, 1500);
            }

            if (token.IsCancellationRequested) return;
            _activeTargetTween = targetNode.CreateTween();
            _activeTargetTween.SetParallel(true);

            _activeTargetTween.TweenProperty(targetNode, "global_position", targetPosition + snapOffset, 0.166f)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.InOut);

            _activeTargetTween.TweenProperty(targetNode, "scale", new Vector2(1.183f, 1.183f), 0.166f)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.InOut);

            if (_activeTargetTween != null && _activeTargetTween.IsValid())
            {
                await WaitForTweenAsync(targetNode, _activeTargetTween, token, 1500);
            }

            if (token.IsCancellationRequested) return;
            _activeTargetTween = targetNode.CreateTween();
            _activeTargetTween.SetParallel(true);

            _activeTargetTween.TweenProperty(targetNode, "global_position", targetPosition, 0.434f)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.InOut);

            _activeTargetTween.TweenProperty(targetNode, "scale", Vector2.One, 0.434f)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.InOut);

            _activeTargetTween.Parallel().TweenProperty(targetNode, "rotation", 0f, 0.434f)
                .SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.InOut);

            if (_activeTargetTween != null && _activeTargetTween.IsValid())
            {
                await WaitForTweenAsync(targetNode, _activeTargetTween, token, 1500);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            GD.PrintErr($"[ChizuruCameraShake] TargetNode error: {ex.Message}");
        }
        finally
        {
            if (targetNode != null && GodotObject.IsInstanceValid(targetNode))
            {
                targetNode.GlobalPosition = targetPosition;
                targetNode.Scale = Vector2.One;
                targetNode.Rotation = 0f;
            }
            _activeTargetTween = null;
        }
    }

    #endregion

    #region StopAllShakes

    public static void StopAllShakes()
    {
        StopCm1();
        StopCm2();
        StopTarget();
        StopCamZoom();
    }

    #endregion

    #region Internal

    private static void StopCm1()
    {
        _cm1Cts?.Cancel();
        _cm1Cts?.Dispose();
        _cm1Cts = null;

        if (_activeCm1Tween != null && GodotObject.IsInstanceValid(_activeCm1Tween) && _activeCm1Tween.IsValid())
        {
            _activeCm1Tween.Kill();
        }
        _activeCm1Tween = null;
    }

    private static void StopCm2()
    {
        _cm2Cts?.Cancel();
        _cm2Cts?.Dispose();
        _cm2Cts = null;

        if (_activeCm2Tween != null && GodotObject.IsInstanceValid(_activeCm2Tween) && _activeCm2Tween.IsValid())
        {
            _activeCm2Tween.Kill();
        }
        _activeCm2Tween = null;
    }

    private static void StopTarget()
    {
        _targetCts?.Cancel();
        _targetCts?.Dispose();
        _targetCts = null;

        if (_activeTargetTween != null && GodotObject.IsInstanceValid(_activeTargetTween) && _activeTargetTween.IsValid())
        {
            _activeTargetTween.Kill();
        }
        _activeTargetTween = null;
    }

    public static void StopCamZoom()
    {
        _camZoomCts?.Cancel();
        _camZoomCts?.Dispose();
        _camZoomCts = null;

        if (_activeCamZoomTween != null && GodotObject.IsInstanceValid(_activeCamZoomTween) && _activeCamZoomTween.IsValid())
        {
            _activeCamZoomTween.Kill();
        }
        _activeCamZoomTween = null;
    }

    #endregion
}
