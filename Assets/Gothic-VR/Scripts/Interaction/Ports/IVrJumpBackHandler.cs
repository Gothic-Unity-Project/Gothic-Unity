namespace Gothic.VR.Interaction.Ports
{
    /// <summary>
    /// Gothic's jump back in a fight: the backend asks it first on every press of the jump button, before the ledge
    /// handler and before jumping. Set with IVrRig.SetJumpBackHandler().
    /// </summary>
    public interface IVrJumpBackHandler
    {
        /// <summary>
        /// true: the press jumps back (or is used up by a running jump back), the backend doesn't jump.
        /// </summary>
        bool TryJumpBack();
    }
}
