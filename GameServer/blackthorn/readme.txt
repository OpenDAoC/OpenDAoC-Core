anything custom to blackthorn should go there


dragonfly (redis setup)
docker run -d -p 6379:6379 ghcr.io/dragonflydb/dragonfly:latest


Troubleshooting:
	1) If the "Restore" process is taking too long, there's likely multiple builds happening at once
	ANYTIME YOU HAVE AN ISSUE, ADD THE SOLUTION HERE

	

Good to know:
	1) Keep pathing works by us baking NF keeps into the actual zone files. The PathingKeepManager tool does this for us.
