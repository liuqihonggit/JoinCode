namespace Structura.Collections
{
// Probe sequence based on triangular numbers, which is guaranteed (since our
// table size is a power of two) to visit every group of elements exactly once.
//
// A triangular probe has us jump by 1 more group every time. So first we
// jump by 1 group (meaning we just continue our linear scan), then 2 groups
// (skipping over 1 group), then 3 groups (skipping over 2 groups), and so on.
//
// The proof is a simple number theory question: i*(i+1)/2 can walk through the complete residue system of 2n
// to prove this, we could prove when "0 <= i <= j < 2n", "i * (i + 1) / 2 mod 2n == j * (j + 1) / 2" iff "i == j"
// sufficient: we could have `(i-j)(i+j+1)=4n*k`, k is integer. It is obvious that if i!=j, the left part is odd, but right is always even.
// So, the the only chance is i==j
// necessary: obvious
// Q.E.D.
internal struct ProbeSeq
{
    internal int pos;
    private int _stride;
    private readonly int _bucket_mask;

    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ProbeSeq(int hash, int bucket_mask)
    {
        this._bucket_mask = bucket_mask;
        this.pos = SwissTableHelper.h1(hash) & bucket_mask;
        this._stride = 0;
    }

    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void move_next()
    {
        // We should have found an empty bucket by now and ended the probe.
        Debug.Assert(this._stride <= _bucket_mask, "Went past end of probe sequence");
        this._stride += SwissTableHelper.GROUP_WIDTH;
        this.pos += this._stride;
        this.pos &= _bucket_mask;
    }
}
}
