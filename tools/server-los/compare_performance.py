"""Compare matched, interleaved actual-provider runs and reject changed answers/assets."""
import json
from pathlib import Path
import statistics
import sys

directory = Path(sys.argv[1])
before=[json.loads((directory/f'before-{i}.json').read_text()) for i in range(1,4)]
after=[json.loads((directory/f'after-{i}.json').read_text()) for i in range(1,4)]
rows=[]
for i, first in enumerate(before[0]['results']):
    for old,new in zip(before,after):
        assert old['assetHashes']==new['assetHashes'], 'Changed asset inputs'
        assert old['results'][i]['answers']==new['results'][i]['answers'], 'Changed visibility results'
        if 'answerDigest' in old['results'][i]:
            assert old['results'][i]['answerDigest']==new['results'][i]['answerDigest'], 'Changed measured ray sequence'
            assert old['results'][i]['workload']==new['results'][i]['workload'], 'Changed workload'
        assert old['results'][i]['checks']==new['results'][i]['checks']
        assert new['results'][i]['allocatedBytesPerCheck']==0
    oldMedian=statistics.median(r['results'][i]['medianUs'] for r in before)
    newMedian=statistics.median(r['results'][i]['medianUs'] for r in after)
    rows.append(dict(zone=first['zone'],beforeMedianUs=oldMedian,afterMedianUs=newMedian,speedup=oldMedian/newMedian,beforeP95Us=statistics.median(r['results'][i]['p95Us'] for r in before),afterP95Us=statistics.median(r['results'][i]['p95Us'] for r in after)))
report=dict(method='Median of three interleaved before/after runs, same 400 rays and assets, 200k warmups + 200k measurements per zone per run. Actual NPC provider, single thread, local workstation. Historical geometry rays are not all gameplay-valid. Doors absent/closed. Timing overhead and scheduling included. Not a production-load or all-zone performance guarantee.',unchangedRays=400,measuredChecksPerVariant=2400000,zeroQueryAllocations=True,minimumZoneMedianSpeedup=min(r['speedup'] for r in rows),aggregateMedianSpeedup=sum(r['beforeMedianUs'] for r in rows)/sum(r['afterMedianUs'] for r in rows),results=rows)
report['targetMet'] = report['minimumZoneMedianSpeedup'] >= 2
(directory/'comparison.json').write_text(json.dumps(report,indent=2)+'\n')
print(json.dumps(report,indent=2))
if not report['targetMet']: raise SystemExit(2)
