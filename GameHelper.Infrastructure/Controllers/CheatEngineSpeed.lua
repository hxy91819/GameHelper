local openedHandle, watchHandle, releaseSignal
local exitTimer
local hotkeys = {}
local stopped = false
local currentSpeed = targetSpeed

local function stopWatching(retargeted)
  if stopped then return end
  stopped = true
  -- Each cleanup is independent so one failed destroy cannot leak other hotkeys.
  for _, hotkey in ipairs(hotkeys) do
    pcall(function() hotkey.destroy() end)
  end
  hotkeys = {}
  if exitTimer then
    pcall(function() exitTimer.Enabled = false end)
    pcall(function() exitTimer.destroy() end)
  end
  if watchHandle and watchHandle ~= 0 then
    pcall(function() executeCodeLocalEx('kernel32.CloseHandle', watchHandle) end)
  end
  if releaseSignal and releaseSignal ~= 0 then
    if retargeted then
      -- Keep the signal until this manually retargeted CE exits. Other failures
      -- can leave a window on the same target, so they must not invite a duplicate.
      pcall(function() executeCodeLocalEx('kernel32.SetEvent', releaseSignal) end)
    else
      pcall(function() executeCodeLocalEx('kernel32.CloseHandle', releaseSignal) end)
    end
  end
end

local function readTargetCreationTime()
  local buffer = createMemoryStream()
  local ok, low, high = pcall(function()
    buffer.Size = 32  -- Four Win32 FILETIMEs; creation time is the first.
    local address = buffer.Memory
    local result = executeCodeLocalEx('kernel32.GetProcessTimes', watchHandle, address, address + 8, address + 16, address + 24)
    if not result or result == 0 then
      return
    end
    return readIntegerLocal(address), readIntegerLocal(address + 4)
  end)
  buffer.destroy()
  -- Compare DWORDs separately so a 64-bit FILETIME is never rounded by Lua.
  return ok and low and high
    and low % 4294967296 == targetStartLow and high % 4294967296 == targetStartHigh
end

local function beginWatching()
  openProcess(targetPid)
  openedHandle = getOpenedProcessHandle()
  if getOpenedProcessID() ~= targetPid or not openedHandle or openedHandle == 0 then return false end
  local cePid = getCheatEngineProcessID()
  watchHandle = duplicateHandle(openedHandle, cePid, cePid)
  if not watchHandle or watchHandle == 0 or not readTargetCreationTime()
      or executeCodeLocalEx('kernel32.WaitForSingleObject', watchHandle, 0) ~= 258 then
    return false
  end
  releaseSignal = executeCodeLocalEx('kernel32.CreateEventA', 0, 1, 0, releaseEventName)
  return releaseSignal ~= nil and releaseSignal ~= 0
end

local function ownsTarget()
  return not stopped and getOpenedProcessID() == targetPid
    and getOpenedProcessHandle() == openedHandle
end

local function applySpeed(speed)
  speedhack_setSpeed(speed)
  currentSpeed = speed
  -- SpeedhackV3 reuses a game's existing Unity hook without restoring this CE
  -- instance's setter. Its requested speed changes, but the live timeScale can stay 1.
  if getAddressSafe('set_timeScaleEntryHook') ~= nil
      and UnityEngineTimeSetTimeScaleMethod == nil then
    assert(LaunchMonoDataCollector(), 'GameHelper: cannot reconnect to the Unity speed hook')
    local timeClass = mono_findClass('UnityEngine', 'Time')
    assert(timeClass and timeClass ~= 0, 'GameHelper: Unity Time class unavailable')
    local getter = mono_class_findMethod(timeClass, 'get_timeScale')
    local setter = mono_class_findMethod(timeClass, 'set_timeScale')
    assert(getter and getter ~= 0 and setter and setter ~= 0,
      'GameHelper: Unity timeScale methods unavailable')
    local currentScale = mono_invoke_method(nil, getter, nil, {})
    assert(type(currentScale) == 'number', 'GameHelper: Unity timeScale is unreadable')
    if currentScale > 0 then
      local mode = readInteger('speedhack_unityspeedhackmethod')
      assert(mode == 0 or mode == 1, 'GameHelper: unknown Unity speed hook mode')
      -- Multiplicative hooks already multiply by targetSpeed; passing targetSpeed
      -- again would produce 2.25 at 1.5x. Zero remains paused until the game resumes.
      mono_invoke_method(nil, setter, nil, {mode == 1 and 1 or speed})
    end
  end
end

local initialized, watching = pcall(beginWatching)
if not initialized or not watching then
  stopWatching()
  print('GameHelper: target has exited, changed identity, or could not be watched')
  closeCE()
  return
end

local ok, err = pcall(function()
  exitTimer = createTimer(getMainForm(), false)
  exitTimer.Interval = 500
  exitTimer.OnTimer = function()
    if not ownsTarget() then
      stopWatching(true)
      return
    end
    local state = executeCodeLocalEx('kernel32.WaitForSingleObject', watchHandle, 0)
    if state == 0 then
      stopWatching()
      closeCE()
    elseif state ~= 258 then
      stopWatching()
      print('GameHelper: stopped exit watcher because the process wait failed')
    end
  end
  exitTimer.Enabled = true

  applySpeed(targetSpeed)
  for _, binding in ipairs(speedHotkeys) do
    local preset = binding.speed
    local hotkey = createHotkey(function()
      if not ownsTarget() then stopWatching(true); return end
      local state = executeCodeLocalEx('kernel32.WaitForSingleObject', watchHandle, 0)
      if state == 0 then stopWatching(); closeCE(); return end
      if state ~= 258 then stopWatching(); return end
      local speed = preset
      if speed == nil then speed = currentSpeed == 1 and targetSpeed or 1 end
      local changed, failure = pcall(applySpeed, speed)
      if not changed then print('GameHelper: speed change failed: ' .. tostring(failure)) end
    end, table.unpack(binding.keys))
    assert(hotkey, 'GameHelper: could not register speed hotkey')
    hotkeys[#hotkeys + 1] = hotkey
    -- Limit repeated activations when the key is held.
    hotkey.DelayBetweenActivate = 250
  end
end)
if not ok then
  stopWatching()
  error(err)
end
