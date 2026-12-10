namespace CXRacers.Race;

/// <summary>One frame of driving input. Steer: -1 = left, +1 = right. Throttle: -1 = brake/reverse, +1 = gas.</summary>
public struct KartInput
{
    public float Throttle;
    public float Steer;
    public bool Drift;
    public bool Respawn;
    public bool UseItem;
}

public interface IKartController
{
    KartInput GetInput(Kart kart, double delta);
}
