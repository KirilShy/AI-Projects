using System.Collections.Generic;
using UnityEngine;

namespace NSWorld.Core
{
    /// <summary>
    /// Anything the operator can click to inspect and follow. Lets the HUD show a vehicle — or any
    /// future entity — without the presentation layer depending on the assembly that defines it.
    /// </summary>
    public interface IInspectable
    {
        string InspectTitle { get; }

        /// <summary>Appends one line per fact worth showing, most important first.</summary>
        void DescribeForInspector(List<string> lines);

        /// <summary>What the camera follows. Satisfied by any Component.</summary>
        Transform transform { get; }
    }
}
