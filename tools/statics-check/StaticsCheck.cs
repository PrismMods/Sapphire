// Runs the static initializers of every type in the mod against one game build, outside the game. A
// failed reflection lookup there (two overloads, a missing member) kills the whole class at first use.
// Initializers that call into the engine can't run here and are skipped. Run through check.sh.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

class StaticsCheck
{
    static int Main(string[] a)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
            a.Skip(1).Select(d => Path.Combine(d, new AssemblyName(e.Name).Name + ".dll")).Where(File.Exists)
             .Select(Assembly.LoadFrom).FirstOrDefault();
        Type[] types;
        try { types = Assembly.LoadFrom(a[0]).GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
        int ran = 0, skipped = 0, bad = 0;
        foreach (var t in types.Where(t => t.TypeInitializer != null && !t.ContainsGenericParameters))
        {
            try { RuntimeHelpers.RunClassConstructor(t.TypeHandle); ran++; }
            catch (Exception e)
            {
                Exception x = e;
                while (x.InnerException != null) x = x.InnerException;
                bool engine = (x.StackTrace ?? "").Contains("UnityEngine.") || x.Message.Contains("UnityEngine.");
                bool lookup = x is AmbiguousMatchException || t.Name == "GameCompat"
                    || !engine && (x is TypeLoadException || x is MissingMemberException || x is NullReferenceException);
                if (lookup) { bad++; Console.WriteLine("  " + t.FullName + ": " + x.GetType().Name + " " + x.Message); }
                else skipped++;
            }
        }
        Console.WriteLine((bad == 0 ? "PASS" : "FAIL") + "  ran " + ran + ", skipped " + skipped + ", bad " + bad);
        return bad == 0 && ran > 0 ? 0 : 1;
    }
}
