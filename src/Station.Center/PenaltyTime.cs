// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
static class PenaltyTime
{
    public static int? Parse(string text)
    {
        var error=new Problem(400,"时长应为正数，可用 30s、15m、1d30h 或永久");
        if(text.Length>64)throw error;
        var value=text.Trim().ToLowerInvariant();
        if(value=="永久")return null;
        if(value.Length==0)throw error;
        long total=0;
        for(int i=0;i<value.Length;){
            int start=i;
            while(i<value.Length&&char.IsAsciiDigit(value[i]))i++;
            if(!int.TryParse(value.AsSpan(start,i-start),out var n))throw error;
            int unit=i==value.Length?(start==0?60:throw error):value[i++] switch{
                'd'=>86400,'h'=>3600,'m'=>60,'s'=>1,_=>throw error
            };
            total+=(long)n*unit;
            if(total>int.MaxValue)throw error;
        }
        return total>0?(int)total:throw error;
    }
}
