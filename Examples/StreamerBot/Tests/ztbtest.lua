-- ZtreamerBot Zua test. Registers the "ztbtest" message type.
--   {"type":"ztbtest","action":"doaction"}  -> sends a DoAction for "ZTB Test - DoAction Target"
--   any other ztbtest message                -> echoes its text and n back to all clients
-- Copy to BepInEx\plugins, then load in game with: /zua load ztbtest.lua

function OnLoad()
    if Ztreamer.Register("ztbtest") then
        Zua.ListenTo("Ztreamer_OnMessage")
    end
end

function OnUnload()
    Ztreamer.Unregister("ztbtest")
end

function Ztreamer_OnMessage(type, data)
    if type ~= "ztbtest" then
        return
    end
    if data.action == "doaction" then
        Ztreamer.DoAction("ztbtest", "ZTB Test - DoAction Target", { via = "zua", n = 4 })
        return
    end
    Ztreamer.Send("ztbtest", { echo = data.text, n = data.n })
end
