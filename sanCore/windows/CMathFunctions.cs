/*
 * Copyright 2025 sanCore, SanForge Studio
 * Created By: Sander Kerkhoff
 */

using System;

namespace sanCore.windows
{
    /// <summary>The functions of the C library that calculate.</summary>
    public static class CMathFunctions
    {
        public static void AddAll()
        {
            One("sqrt", Math.Sqrt);
            One("cbrt", Math.Cbrt);
            One("sin", Math.Sin);
            One("cos", Math.Cos);
            One("tan", Math.Tan);
            One("asin", Math.Asin);
            One("acos", Math.Acos);
            One("atan", Math.Atan);
            One("sinh", Math.Sinh);
            One("cosh", Math.Cosh);
            One("tanh", Math.Tanh);
            One("asinh", Math.Asinh);
            One("acosh", Math.Acosh);
            One("atanh", Math.Atanh);
            One("exp", Math.Exp);
            One("exp2", x => Math.Pow(2, x));
            One("expm1", x => Math.Abs(x) < 1e-5 ? x + x * x / 2 : Math.Exp(x) - 1);
            One("log", Math.Log);
            One("log2", Math.Log2);
            One("log10", Math.Log10);
            One("log1p", x => Math.Abs(x) < 1e-5 ? x - x * x / 2 : Math.Log(1 + x));
            One("floor", Math.Floor);
            One("ceil", Math.Ceiling);
            One("trunc", Math.Truncate);
            One("round", x => Math.Round(x, MidpointRounding.AwayFromZero));
            One("rint", x => Math.Round(x, MidpointRounding.ToEven));
            One("nearbyint", x => Math.Round(x, MidpointRounding.ToEven));
            One("fabs", Math.Abs);
            Two("pow", Math.Pow);
            Two("atan2", Math.Atan2);
            Two("fmod", (a, b) => a % b);
            Two("remainder", Math.IEEERemainder);
            Two("hypot", (a, b) => Math.Sqrt(a * a + b * b));
            Two("fmin", (a, b) => double.IsNaN(a) ? b : double.IsNaN(b) ? a : Math.Min(a, b));
            Two("fmax", (a, b) => double.IsNaN(a) ? b : double.IsNaN(b) ? a : Math.Max(a, b));
            Two("copysign", Math.CopySign);
            Two("fdim", (a, b) => a > b ? a - b : 0);
            WindowsCalls.AddC("_hypot", c => c.ReturnDouble(Math.Sqrt(Math.Pow(c.Double(), 2) + Math.Pow(c.Double(), 2))));
            WindowsCalls.AddC("_copysign", c =>
            {
                double value = c.Double();
                return c.ReturnDouble(Math.CopySign(value, c.Double()));
            });
            WindowsCalls.AddC("ldexp scalbn scalbln _scalb", c =>
            {
                double value = c.Double();
                return c.ReturnDouble(Math.ScaleB(value, c.Int()));
            });
            WindowsCalls.AddC("ldexpf scalbnf", c =>
            {
                float value = c.Single();
                return c.ReturnSingle(MathF.ScaleB(value, c.Int()));
            });
            WindowsCalls.AddC("frexp", c =>
            {
                double value = c.Double();
                int exponent = value == 0 || !double.IsFinite(value) ? 0 : Math.ILogB(value) + 1;
                c.Memory.Write(c.Pointer(), exponent);
                return c.ReturnDouble(Math.ScaleB(value, -exponent));
            });
            WindowsCalls.AddC("modf", c =>
            {
                double value = c.Double(), whole = Math.Truncate(value);
                c.Memory.Write(c.Pointer(), whole);
                return c.ReturnDouble(double.IsInfinity(value) ? 0 : Math.CopySign(value - whole, value));
            });
            WindowsCalls.AddC("modff", c =>
            {
                float value = c.Single(), whole = MathF.Truncate(value);
                c.Memory.Write(c.Pointer(), whole);
                return c.ReturnSingle(float.IsInfinity(value) ? 0 : MathF.CopySign(value - whole, value));
            });
            WindowsCalls.AddC("lround lrint", c => (ulong)(long)Math.Round(c.Double(), MidpointRounding.AwayFromZero));
            WindowsCalls.AddC("llround llrint", c => c.ReturnLong((long)Math.Round(c.Double(), MidpointRounding.AwayFromZero)));
            WindowsCalls.AddC("_isnan", c => double.IsNaN(c.Double()) ? 1ul : 0);
            WindowsCalls.AddC("_finite", c => double.IsFinite(c.Double()) ? 1ul : 0);
            WindowsCalls.AddC("_fpclass", c => c.Double() switch
            {
                double.NaN => 2,
                double.NegativeInfinity => 4,
                double.PositiveInfinity => 0x200,
                < 0 => 8,
                > 0 => 0x100,
                _ => 0x40,
            });
            WindowsCalls.AddC("_dclass", c => Kind(c.Double()));
            WindowsCalls.AddC("_fdclass", c => Kind(c.Single()));
            WindowsCalls.AddC("_dsign", c => double.IsNegative(c.Double()) ? 0x8000ul : 0);
            WindowsCalls.AddC("_fdsign", c => float.IsNegative(c.Single()) ? 0x8000ul : 0);
        }

        private static ulong Kind(double value)
            => double.IsNaN(value) ? 2 : double.IsInfinity(value) ? 1 : value == 0 ? 0 : double.IsSubnormal(value) ? ulong.MaxValue - 1 : ulong.MaxValue;

        /// <summary>Adds a function, and the same one for the smaller kind of decimals, which has an f behind its name.</summary>
        private static void One(string name, Func<double, double> work)
        {
            WindowsCalls.AddC(name, c => c.ReturnDouble(work(c.Double())));
            WindowsCalls.AddC(name + "f", c => c.ReturnSingle((float)work(c.Single())));

            // Compilers for 32 bits have a second way to call the usual ones, with the numbers in the old float registers
            WindowsCalls.AddC("_CI" + name, c =>
            {
                c.Cpu.PushFloat(work(c.Cpu.PopFloat()));
                return c.Cpu[Cpu.Rax];
            });
        }

        private static void Two(string name, Func<double, double, double> work)
        {
            WindowsCalls.AddC(name, c =>
            {
                double a = c.Double();
                return c.ReturnDouble(work(a, c.Double()));
            });
            WindowsCalls.AddC(name + "f", c =>
            {
                float a = c.Single();
                return c.ReturnSingle((float)work(a, c.Single()));
            });
            WindowsCalls.AddC("_CI" + name, c =>
            {
                double b = c.Cpu.PopFloat(), a = c.Cpu.PopFloat();
                c.Cpu.PushFloat(work(a, b));
                return c.Cpu[Cpu.Rax];
            });
        }
    }
}
