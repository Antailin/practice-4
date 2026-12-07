CREATE TABLE IF NOT EXISTS users (
 id INTEGER PRIMARY KEY, login TEXT NOT NULL, login_key TEXT NOT NULL UNIQUE, password_hash TEXT NOT NULL,
 role TEXT NOT NULL CHECK(role IN ('Customer','Admin'))
);
CREATE TABLE IF NOT EXISTS categories (id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE);
CREATE TABLE IF NOT EXISTS products (
 id INTEGER PRIMARY KEY, name TEXT NOT NULL, description TEXT NOT NULL,
 category_id INTEGER NOT NULL REFERENCES categories(id), price_cents INTEGER NOT NULL CHECK(price_cents > 0),
 image TEXT NOT NULL, stock INTEGER NOT NULL CHECK(stock >= 0), pack_size INTEGER NOT NULL CHECK(pack_size > 0),
 available INTEGER NOT NULL CHECK(available IN (0,1))
);
CREATE TABLE IF NOT EXISTS pickup_points (
 id INTEGER PRIMARY KEY, name TEXT NOT NULL, address TEXT NOT NULL, active INTEGER NOT NULL CHECK(active IN (0,1))
);
CREATE TABLE IF NOT EXISTS cart (
 user_id INTEGER NOT NULL REFERENCES users(id), product_id INTEGER NOT NULL REFERENCES products(id),
 quantity INTEGER NOT NULL CHECK(quantity > 0), PRIMARY KEY(user_id,product_id)
);
CREATE TABLE IF NOT EXISTS favorites (
 user_id INTEGER NOT NULL REFERENCES users(id), product_id INTEGER NOT NULL REFERENCES products(id),
 PRIMARY KEY(user_id,product_id)
);
CREATE TABLE IF NOT EXISTS reviews (
 id INTEGER PRIMARY KEY, product_id INTEGER NOT NULL REFERENCES products(id), user_id INTEGER NOT NULL REFERENCES users(id),
 rating INTEGER NOT NULL CHECK(rating BETWEEN 1 AND 5), comment TEXT NOT NULL, created_at TEXT NOT NULL,
 UNIQUE(product_id,user_id)
);
CREATE TABLE IF NOT EXISTS orders (
 id INTEGER PRIMARY KEY, user_id INTEGER NOT NULL REFERENCES users(id), created_at TEXT NOT NULL,
 status TEXT NOT NULL CHECK(status IN ('Placed','Processing','InDelivery','Ready','Received','Cancelled')),
 method TEXT NOT NULL CHECK(method IN ('Delivery','Pickup')), delivery_address TEXT,
 pickup_id INTEGER REFERENCES pickup_points(id), pickup_location_at_purchase TEXT,
 CHECK ((method='Delivery' AND delivery_address IS NOT NULL AND pickup_id IS NULL AND pickup_location_at_purchase IS NULL)
     OR (method='Pickup' AND delivery_address IS NULL AND pickup_id IS NOT NULL AND pickup_location_at_purchase IS NOT NULL))
);
CREATE TABLE IF NOT EXISTS order_items (
 order_id INTEGER NOT NULL REFERENCES orders(id), product_id INTEGER NOT NULL REFERENCES products(id),
 product_name_at_purchase TEXT NOT NULL, quantity INTEGER NOT NULL CHECK(quantity>0),
 unit_price_cents INTEGER NOT NULL CHECK(unit_price_cents>0), PRIMARY KEY(order_id,product_id)
);
CREATE VIEW IF NOT EXISTS order_totals AS
 SELECT order_id,SUM(quantity*unit_price_cents) AS total_cents FROM order_items GROUP BY order_id;
CREATE INDEX IF NOT EXISTS orders_owner ON orders(user_id, created_at);
CREATE INDEX IF NOT EXISTS reviews_product ON reviews(product_id);
INSERT OR IGNORE INTO categories VALUES (1,'Для дома'),(2,'Канцелярия'),(3,'Аксессуары');
INSERT OR IGNORE INTO products VALUES
 (1,'Керамическая кружка','Матовая кружка из керамики, 350 мл.',1,35000,'mug.jpg',18,1,1),
 (2,'Набор карандашей','Графитовые карандаши HB для записей и рисунков.',2,19000,'pencils.jpg',30,6,1),
 (3,'Хлопковый шопер','Плотная ткань и длинные ручки.',3,65000,'bag.jpg',12,1,1),
 (4,'Блокнот в точку','Компактный блокнот A5, 80 листов.',2,30000,'notebook.jpg',25,1,1);
INSERT OR IGNORE INTO pickup_points VALUES
 (1,'Центральный','Москва, ул. Арбат, 12',1),(2,'Северный','Москва, ул. Лесная, 5',1);
