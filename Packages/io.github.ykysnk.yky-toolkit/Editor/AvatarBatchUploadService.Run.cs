#if YKYTOOLKIT_VRC_AVATARS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using io.github.ykysnk.utils;
using io.github.ykysnk.utils.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    internal static partial class AvatarBatchUploadService
    {
        #region Run loop

        private static void LaunchRun()
        {
            _runId++;
            _taskRunning = true;
            RunSafelyAsync(_runId).Forget();
        }

        private static async UniTask RunSafelyAsync(long runId)
        {
            try
            {
                await RunAsync();
            }
            catch (Exception ex)
            {
                Utils.LogError(LogPrefix, "Fatal error in avatar batch upload: " + ex);
                try
                {
                    if (_runId != runId) return;
                    if (_state != null)
                    {
                        MarkAllRemainingSkipped("Upload failed: " + ex.Message, false);
                        await FinishWithRollbackAsync(AvatarBatchUploadStatus.Failed, "Upload failed: " + ex.Message);
                    }
                    else
                    {
                        Complete(AvatarBatchUploadStatus.Failed, "Upload failed: " + ex.Message, true);
                    }
                }
                catch (Exception inner)
                {
                    Utils.LogError(LogPrefix, "Failed to finalize avatar upload after an error: " + inner.Message);
                    if (_runId == runId) ForceResetToFailed("Upload failed: " + ex.Message);
                }
            }
            finally
            {
                if (_runId == runId) _taskRunning = false;
            }
        }

        private static async UniTask RunAsync()
        {
            var token = _cts?.Token ?? CancellationToken.None;
            try
            {
                if (_state == null) return;

                if (_state.phase == PhaseRollback)
                {
                    await ProcessRollbackAsync();
                    return;
                }

                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return;
                }

                _currentMessage = "Preparing VRChat SDK...";
                NotifyChanged();
                var readyError = await EnsureSdkReadyAsync(token);
                ThrowIfImmediateAbort(token);
                if (!string.IsNullOrEmpty(readyError))
                {
                    Utils.LogError(LogPrefix, readyError);
                    MarkAllRemainingSkipped(readyError!, false);
                    await FinishWithRollbackAsync(AvatarBatchUploadStatus.Failed, "Upload failed: " + readyError);
                    return;
                }

                var builder = _activeBuilder;
                if (builder == null)
                {
                    const string message = "VRChat SDK avatar builder is not available.";
                    MarkAllRemainingSkipped(message, false);
                    await FinishWithRollbackAsync(AvatarBatchUploadStatus.Failed, "Upload failed: " + message);
                    return;
                }

                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return;
                }

                if (_state.phase == PhaseUpload)
                {
                    var firstPassComplete = await RunUploadPhaseAsync(builder, token);
                    if (!firstPassComplete || _state == null) return;

                    if (_state.deferFailedRetries && _state.retryCount > 0 && HasPendingRetryFailures())
                    {
                        // All first-pass jobs across all selected platforms have been attempted once. Failures are
                        // retried only now, in deferred retry rounds of retryCount.
                        _state.phase = PhaseRetry;
                        _state.retryRound = 1;
                        _state.currentPlatformIndex = 0;
                        _state.currentEntryIndex = 0;
                        _currentAvatarName = "";
                        _currentPlatformDisplayName = "";
                        _currentMessage = $"Retrying failed uploads (round 1/{_state.retryCount})...";
                        SaveState();
                        NotifyChanged();
                    }
                }

                if (_state.phase == PhaseRetry)
                {
                    await RunRetryPhaseAsync(builder, token);
                    return;
                }

                if (_state.phase == PhaseRollback)
                {
                    await ProcessRollbackAsync();
                    return;
                }

                await FinishAfterPhasesAsync();
            }
            catch (OperationCanceledException)
            {
                await HandleCancelledAsync();
            }
            catch (Exception ex)
            {
                await HandleUnexpectedErrorAsync(ex);
            }
        }

        /// <summary>
        ///     Runs the first pass: every selected avatar x platform job is attempted exactly once. With
        ///     <see cref="PendingState.deferFailedRetries" /> failures are recorded and deferred to the retry phase.
        ///     When <see cref="PendingState.continueUploadOnError" /> is false, remaining first-pass jobs are skipped as
        ///     soon as one fails, but the deferred retry rounds still run for the jobs that already failed.
        /// </summary>
        private static async UniTask<bool> RunUploadPhaseAsync(IVRCSdkAvatarBuilderApi builder, CancellationToken token)
        {
            while (_state != null && _state.phase == PhaseUpload)
            {
                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return false;
                }

                if (_state.currentPlatformIndex >= _state.platforms.Count) return true;

                ThrowIfImmediateAbort(token);

                var platformIndex = _state.currentPlatformIndex;
                var platform = (AvatarUploadPlatform)_state.platforms[platformIndex];
                var platformName = GetPlatformDisplayName(platform);

                if (_state.currentEntryIndex < 0) _state.currentEntryIndex = 0;
                if (_state.currentEntryIndex >= _state.entryIds.Count)
                {
                    AdvancePlatform();
                    SaveState();
                    continue;
                }

                // Check the per-avatar platform switches before switching Unity's build target or touching the
                // VRChat API, so a platform with nothing enabled on the selected avatars is skipped cleanly.
                var anySupportedForPlatform = false;
                for (var ei = _state.currentEntryIndex; ei < _state.entryIds.Count; ei++)
                {
                    if (!IsPlatformEnabledInState(ei, platform)) continue;
                    anySupportedForPlatform = true;
                    break;
                }

                if (!anySupportedForPlatform)
                {
                    _currentPlatformDisplayName = platformName;
                    _currentMessage = $"Skipping avatars for {platformName}: platform is not enabled in Avatar Upload Settings.";
                    NotifyChanged();
                    _state.currentEntryIndex = _state.entryIds.Count;
                    AdvancePlatform();
                    SaveState();
                    NotifyChanged();
                    continue;
                }

                var prep = PreparePlatformForUpload(platformIndex, false);
                if (prep == PlatformPrepResult.Unavailable)
                {
                    AdvancePlatform();
                    SaveState();
                    NotifyChanged();
                    continue;
                }
                if (prep == PlatformPrepResult.Suspended) return false;

                _currentPlatformDisplayName = platformName;
                while (_state.currentEntryIndex < _state.entryIds.Count)
                {
                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return false;
                    }

                    ThrowIfImmediateAbort(token);

                    var entryIndex = _state.currentEntryIndex;
                    var entryId = _state.entryIds[entryIndex];
                    if (!IsPlatformEnabledInState(entryIndex, platform))
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }

                    var cachedName = GetCachedAvatarName(entryId);
                    AvatarUploadItemResult result;
                    _currentAvatarName = cachedName;
                    _currentMessage = $"Uploading {cachedName} for {platformName}...";
                    NotifyChanged();
                    try
                    {
                        result = await UploadItemAsync(entryId, platform, builder, token);
                    }
                    catch (OperationCanceledException)
                    {
                        var cancelled = CreateSkippedResult(entryId, cachedName, platform, "Cancelled.", true);
                        AppendResultAndAdvance(cancelled);
                        SaveState();
                        NotifyChanged();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        result = CreateSkippedResult(entryId, cachedName, platform, GetErrorMessage(ex), false);
                    }

                    AppendResultAndAdvance(result);
                    SaveState();
                    NotifyChanged();

                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return false;
                    }

                    if (!result.success && !result.skipped)
                    {
                        if (!_state.deferFailedRetries)
                        {
                            if (!_state.continueUploadOnError)
                            {
                                MarkAllRemainingSkipped("Skipped because a previous upload failed.", true);
                                SaveState();
                                await FinishWithRollbackAsync(
                                    AvatarBatchUploadStatus.Failed,
                                    BuildCompletionMessage("Upload stopped after an error"));
                                return false;
                            }
                        }
                        else if (!_state.continueUploadOnError)
                        {
                            _state.stoppedOnError = true;
                            MarkAllRemainingSkipped("Skipped because a previous upload failed.", true);
                            SaveState();
                            NotifyChanged();
                            return true;
                        }
                    }

                    if (_state.delayMilliseconds > 0 && _state.currentEntryIndex < _state.entryIds.Count)
                    {
                        await DelayWithAbortAsync(_state.delayMilliseconds, token);
                    }
                }

                AdvancePlatform();
                SaveState();
            }

            return true;
        }

        /// <summary>
        ///     Runs deferred retry rounds. Each round scans platforms and entries in deterministic order and retries
        ///     every job whose result is still a non-skipped failure once. Results are updated in place, never appended.
        /// </summary>
        private static async UniTask RunRetryPhaseAsync(IVRCSdkAvatarBuilderApi builder, CancellationToken token)
        {
            while (_state != null && _state.phase == PhaseRetry)
            {
                if (_abortAfterCurrent || _abortImmediate)
                {
                    await AbortNowAsync();
                    return;
                }

                if (_state.currentPlatformIndex >= _state.platforms.Count)
                {
                    if (HasPendingRetryFailures() && _state.retryRound < _state.retryCount)
                    {
                        _state.retryRound++;
                        _state.currentPlatformIndex = 0;
                        _state.currentEntryIndex = 0;
                        _currentAvatarName = "";
                        _currentPlatformDisplayName = "";
                        _currentMessage = $"Retrying failed uploads (round {_state.retryRound}/{_state.retryCount})...";
                        SaveState();
                        NotifyChanged();
                        continue;
                    }

                    SaveState();
                    await FinishAfterPhasesAsync();
                    return;
                }

                ThrowIfImmediateAbort(token);

                var platformIndex = _state.currentPlatformIndex;
                var platform = (AvatarUploadPlatform)_state.platforms[platformIndex];
                var platformName = GetPlatformDisplayName(platform);

                var prep = PreparePlatformForUpload(platformIndex, true);
                if (prep == PlatformPrepResult.Unavailable)
                {
                    AdvancePlatform();
                    SaveState();
                    NotifyChanged();
                    continue;
                }
                if (prep == PlatformPrepResult.Suspended) return;

                if (_state.currentEntryIndex < 0) _state.currentEntryIndex = 0;
                _currentPlatformDisplayName = platformName;
                while (_state.currentEntryIndex < _state.entryIds.Count)
                {
                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return;
                    }

                    ThrowIfImmediateAbort(token);

                    var entryIndex = _state.currentEntryIndex;
                    if (!IsPlatformEnabledInState(entryIndex, platform))
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }
                    var entryId = _state.entryIds[entryIndex];
                    var existingIndex = FindResultIndex(platform, entryId);
                    if (existingIndex < 0)
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }

                    var existing = _results[existingIndex];
                    if (existing == null || existing.success || existing.skipped)
                    {
                        _state.currentEntryIndex++;
                        continue;
                    }

                    var cachedName = GetCachedAvatarName(entryId);
                    _currentAvatarName = cachedName;
                    _currentMessage =
                        $"Retrying {cachedName} for {platformName} (round {_state.retryRound}/{_state.retryCount})...";
                    NotifyChanged();

                    AvatarUploadItemResult retryResult;
                    try
                    {
                        retryResult = await UploadItemAsync(entryId, platform, builder, token);
                    }
                    catch (OperationCanceledException)
                    {
                        existing.success = false;
                        existing.skipped = true;
                        existing.message = "Cancelled.";
                        _state.currentEntryIndex++;
                        SaveState();
                        NotifyChanged();
                        throw;
                    }
                    catch (Exception ex)
                    {
                        retryResult = CreateSkippedResult(entryId, cachedName, platform, GetErrorMessage(ex), false);
                    }

                    ApplyRetryResult(existingIndex, retryResult, entryId, cachedName, platform);
                    _state.currentEntryIndex++;
                    SaveState();
                    NotifyChanged();

                    if (_abortAfterCurrent || _abortImmediate)
                    {
                        await AbortNowAsync();
                        return;
                    }

                    if (_state.delayMilliseconds > 0 && _state.currentEntryIndex < _state.entryIds.Count)
                    {
                        await DelayWithAbortAsync(_state.delayMilliseconds, token);
                    }
                }

                AdvancePlatform();
                SaveState();
            }
        }

        #endregion
    }
}
#endif
