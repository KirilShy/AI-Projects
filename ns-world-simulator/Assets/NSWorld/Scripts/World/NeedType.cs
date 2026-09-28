namespace NSWorld.World
{
    /// <summary>
    /// Drives that decay over time and are restored by places or actions.
    ///
    /// Lives in the World assembly rather than Agents because places advertise what they restore —
    /// the vocabulary has to be shared between "what I need" and "what this affords".
    /// Robot-specific drives (battery, maintenance) are in the same enum on purpose: a robot low on
    /// battery and a citizen who is hungry take structurally identical decisions.
    /// </summary>
    public enum NeedType
    {
        None = 0,
        Energy = 1,      // sleep / rest
        Hunger = 2,      // food
        Social = 3,      // company
        Recreation = 4,  // leisure, parks
        Income = 5,      // work
        Battery = 6,     // robots
        Maintenance = 7  // robots
    }
}
