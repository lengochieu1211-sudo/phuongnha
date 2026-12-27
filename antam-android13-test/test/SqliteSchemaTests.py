"""Regression: execute extracted Java CREATE TABLE + every rawQuery on real SQLite."""
import sqlite3,re,pathlib
text=pathlib.Path('src/main/java/com/antam/seniorcare/data/DatabaseHelper.java').read_text()
creates=re.findall(r'db\.execSQL\((.*?)\);',text,re.S)
ddl=[''.join(re.findall(r'"([^"]*)"',c)) for c in creates if 'CREATE TABLE' in c]
queries=re.findall(r'db\.rawQuery\("([^"]+)"',text)
assert len(ddl)==5 and len(queries)==7, (len(ddl),len(queries))
def run(migration=False):
 c=sqlite3.connect(':memory:')
 for statement in ddl:
  if migration and 'CREATE TABLE health_readings' in statement:
   statement=re.sub(r'(?:hr_measured_at|spo2_measured_at|bp_measured_at) INTEGER DEFAULT 0,','',statement)
  c.execute(statement)
 if migration:
  c.execute("INSERT INTO health_readings(timestamp,heart_rate,source) VALUES(12,72,'User')")
  for statement in re.findall(r'db\.execSQL\("(ALTER TABLE[^"]+)"\)',text): c.execute(statement)
  assert c.execute("SELECT heart_rate, hr_measured_at FROM health_readings WHERE source='User'").fetchone()==(72,0)
 for q in queries:
  args=tuple(0 if i==0 else 200 for i in range(q.count('?')))
  if 'LIMIT ?' in q: args=tuple(10 if i==len(args)-1 else v for i,v in enumerate(args))
  c.execute(q,args).fetchall()
 # Exercise exact query for meals: empty, prior day, current day, next-day boundary.
 mealq=next(q for q in queries if 'FROM meals' in q)
 assert not c.execute(mealq,(100,200)).fetchall()
 c.executemany("INSERT INTO meals(timestamp,food_name) VALUES(?,?)",[(99,'Yesterday'),(100,'Start'),(150,'Today'),(200,'Tomorrow')])
 cur=c.execute(mealq,(100,200)); cols=[x[0] for x in cur.description]; rows=cur.fetchall()
 assert [row[cols.index('food_name')] for row in rows]==['Today','Start']
 assert {'id','timestamp','meal_type','food_name','calories','carbs_g','sugar_g','sodium_mg','protein_g','fiber_g','gi','has_caffeine','note'}<=set(cols)
 print(('Migration v1->v2' if migration else 'Fresh schema v2')+': 7 raw queries + meal empty/current/day boundary PASS')
run();run(True)
print('SQLITE SCHEMA REGRESSION PASS')
