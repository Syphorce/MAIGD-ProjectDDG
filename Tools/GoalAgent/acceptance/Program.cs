// FROZEN acceptance harness (Engineering Lead, 2026-11-06). The coding agent must not edit anything under acceptance/.
// Runs every public static method named T_* in every static class named Acc_* and prints one RESULT line per test.
using System;
using System.Linq;
using System.Reflection;

public static class A
{
    public static void True(bool cond, string msg = "expected true") { if (!cond) throw new Exception(msg); }
    public static void Eq<T>(T expected, T actual, string what = "value")
    {
        if (!Equals(expected, actual)) throw new Exception(what + ": expected " + expected + " but was " + actual);
    }
    public static void Near(double expected, double actual, double tol, string what = "value")
    {
        if (Math.Abs(expected - actual) > tol) throw new Exception(what + ": expected " + expected + " +/- " + tol + " but was " + actual);
    }
    public static void Throws<T>(Action a) where T : Exception
    {
        try { a(); }
        catch (T) { return; }
        catch (Exception e) { throw new Exception("expected " + typeof(T).Name + " but got " + e.GetType().Name); }
        throw new Exception("expected " + typeof(T).Name + " but nothing was thrown");
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        int pass = 0, fail = 0, groups = 0;
        foreach (var t in typeof(Program).Assembly.GetTypes().Where(x => x.Name.StartsWith("Acc_")).OrderBy(x => x.Name))
        {
            groups++;
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(x => x.Name.StartsWith("T_")).OrderBy(x => x.Name))
            {
                try { m.Invoke(null, null); Console.WriteLine("RESULT " + t.Name + " " + m.Name + " PASS"); pass++; }
                catch (TargetInvocationException e) { Console.WriteLine("RESULT " + t.Name + " " + m.Name + " FAIL " + e.InnerException.GetType().Name + ": " + e.InnerException.Message); fail++; }
            }
        }
        Console.WriteLine("SUMMARY groups=" + groups + " pass=" + pass + " fail=" + fail);
        return (groups == 0 || pass == 0 || fail > 0) ? 1 : 0;
    }
}
