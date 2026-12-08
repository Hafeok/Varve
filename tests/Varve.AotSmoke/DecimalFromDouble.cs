// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Text;
using Varve.Xsd;

namespace Varve.AotSmoke;

/// <summary>
/// The cast of a double to <c>xsd:decimal</c> (#439), run by the desktop's
/// tests, the AOT binary and the browser app: XPath Functions and Operators
/// 3.1 §19.1.2.3's nearest decimal, ties toward zero, computed by
/// <see cref="XsdDecimal.TryFromDouble"/> from the double's bits. Each runtime
/// must print <see cref="Expected"/> byte for byte, so the answer does not
/// depend on the runtime's own conversion.
/// </summary>
internal static class DecimalFromDoubleSmoke
{
    internal const string Expected =
        "decimal: 1.229999999999999982 0.100000000000000006 -0.100000000000000006"
        + " 0.000001907348632812 0.000005722045898437 -0.000005722045898437 1.000005722045898437"
        + " 170141183460469211136 -170141183460469211136 none none"
        + " 0 0 0.000000000000000001 0 none none none";

    internal static string Run()
    {
        double largest = 170141183460469211136d;
        double[] values =
        [
            1.23e0, 0.1e0, -0.1e0,
            1.9073486328125e-6, 5.7220458984375e-6, -5.7220458984375e-6, 1.0000057220458984375,
            largest, -largest, Math.BitIncrement(largest), -Math.BitIncrement(largest),
            double.Epsilon, -0.0, 5e-19, Math.BitDecrement(5e-19),
            double.NaN, double.PositiveInfinity, double.NegativeInfinity,
        ];

        StringBuilder line = new("decimal:");
        foreach (double value in values)
        {
            line.Append(' ').Append(XsdDecimal.TryFromDouble(new XsdDouble(value), out XsdDecimal result) ? result.ToString() : "none");
        }

        return line.ToString();
    }
}
