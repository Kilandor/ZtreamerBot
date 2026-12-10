using System;

// Target of the DoAction dispatcher tests. Logs the arguments a DoAction passed.
public class CPHInline
{
    public bool Execute()
    {
        CPH.LogInfo("[ZTB TEST] target ran: via=" + Arg("via") + " n=" + Arg("n") + " flag=" + Arg("flag") +
                    " nested=" + Arg("nested") + " message=" + Arg("message"));
        return true;
    }

    private string Arg(string name)
    {
        object value;
        if (!args.TryGetValue(name, out value))
            return "(none)";
        return value == null ? "null" : value.GetType().Name + ":" + value;
    }
}
